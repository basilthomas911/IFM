using System.Text.Json;
using TomasAI.IFM.Application.Identity;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyPaperOwner(IServiceProvider defaultServices, IHostEnvironment environment, ITradeBroker defaultBroker,
    IActorSupervisor supervisor, IParameterSetsApi parameters, IDbContextFactory databases, IPostgresEventTransaction tx,
    FinancialAuthorityPreparationStore financial, Func<FinancialAuthorityPreparation> preparation,
    DevelopmentTradingPortfolioOptions options, IntrinsicTimeStrategyWorkflowOptions defaultWorkflow,
    EsDailyDeploymentStore deployments, ISequenceIdApi identifiers, TimeProvider defaultClock, ILogger<EsDailyPaperOwner> logger,
    EsDailyReplayExecutionBinding? defaultReplay = null, IEsDailyOriginalJournalReaderFactory? originalJournalReaders = null,
    IEsDailyPaperRunContextAccessor? runContexts = null)
    : BackgroundService
{
    // Preserve the previous optional-journal constructor ABI for compiled callers.
    public EsDailyPaperOwner(IServiceProvider services, IHostEnvironment environment, ITradeBroker broker,
        IActorSupervisor supervisor, IParameterSetsApi parameters, IDbContextFactory databases, IPostgresEventTransaction tx,
        FinancialAuthorityPreparationStore financial, Func<FinancialAuthorityPreparation> preparation,
        DevelopmentTradingPortfolioOptions options, IntrinsicTimeStrategyWorkflowOptions workflow,
        EsDailyDeploymentStore deployments, ISequenceIdApi identifiers, TimeProvider clock, ILogger<EsDailyPaperOwner> logger,
        EsDailyReplayExecutionBinding? replay, IEsDailyOriginalJournalReaderFactory? originalJournalReaders)
        : this(services,environment,broker,supervisor,parameters,databases,tx,financial,preparation,options,workflow,deployments,identifiers,clock,logger,replay,originalJournalReaders,null) { }
    // Preserve the qualified constructor ABI for already-compiled normal callers.
    public EsDailyPaperOwner(IServiceProvider services, IHostEnvironment environment, ITradeBroker broker,
        IActorSupervisor supervisor, IParameterSetsApi parameters, IDbContextFactory databases, IPostgresEventTransaction tx,
        FinancialAuthorityPreparationStore financial, Func<FinancialAuthorityPreparation> preparation,
        DevelopmentTradingPortfolioOptions options, IntrinsicTimeStrategyWorkflowOptions workflow,
        EsDailyDeploymentStore deployments, ISequenceIdApi identifiers, TimeProvider clock, ILogger<EsDailyPaperOwner> logger,
        EsDailyReplayExecutionBinding? replay)
        : this(services,environment,broker,supervisor,parameters,databases,tx,financial,preparation,options,workflow,deployments,identifiers,clock,logger,replay,null) { }
    IEsDailyBoundedOriginalJournalReader OriginalSnapshotJournal(EsDailyJournalReadLimits limits)
        => originalJournalReaders?.Create(limits) ?? new EsDailyBoundedOriginalJournalReader(databases, limits);
    internal sealed record Active(EsDailySessionEntityId Id, ParameterVersionRef Publication, EsDailyExecutionGrant Grant,
        EsDailyExecutionSession Session, DateTime Flatten, EsDailyPaperRoute Route, Func<CancellationToken,Task<EsDailyExecutionSession>> Start);
    public bool Ready => running?.Session.IsReady == true && workflow.SubmissionRoute == running.Route && Failure == null;
    public string? OpeningBlockReason {
        get {
            if (wavePosition.Read().AdmissionRevision > 0 && wavePosition.OpeningBlockReason is {} waveBlock) return waveBlock;
            if (!Ready) return "SessionNotReady";
            if (replay?.RamSource?.OpeningCount > 0) return "MaterialProtectionPending";
            var active = running;
            return active is null ? "SessionNotReady" : active.Session.OpeningBlockReason;
        }
    }
    public void BindRamMaterialScope(Func<IDisposable> enter) => (replay
        ?? throw new InvalidOperationException("BACKTEST.EXECUTION.REPLAY_BINDING_REQUIRED")).BindMaterialScope(enter);
    public DateOnly? SessionDate => running?.Id.Date;
    public EsDailyExecutionGrant? ActiveGrant => running?.Grant;

    async Task<CapacityUsed[]> UsageAsync(FinancialAuthorityPreparationSnapshot snapshot,CancellationToken token)
    {
        var result = await new FinancialQueryStore(tx).ReadAsync(new FinancialReadScope { PortfolioId = snapshot.Book.PortfolioId,
            Access = new("EsDailyPaper",["PortfolioAdministrator"]) },new GetCapacityUsageRequest(),token);
        if (result.Value == null || result.FinancialRevision != snapshot.Revision)
            throw new InvalidOperationException("ES_DAILY.CAPACITY_REVISION_CHANGED");
        return result.Value.Scopes;
    }

    public async Task<CapacityRequirements> PreviewAsync(EsDailyExecutionPlan plan,ParameterVersionRef publication,
        IEnumerable<ParameterSetVersion> children,EsDailyPublishedPortfolioRiskPolicy[] policies,CancellationToken token)
    {
        if (!environment.IsDevelopment() || !workflow.Enabled || !workflow.OpeningExecutionsEnabled ||
            workflow.LocalDecisionRuntimeEnabled || !workflow.EsDailyOnly ||
            await deployments.FindByPortfolioAsync(publication,token) == null)
            throw new InvalidOperationException("ES_DAILY.WORKFLOW_NOT_READY");
        var now = clock.GetUtcNow().UtcDateTime;
        var preview = await preparation().PrepareAsync(new() { PortfolioId = plan.Portfolio,
            Access = new("EsDailyPaper",["PortfolioAdministrator","LedgerConfigure"]) },new(true),token,
            new(plan.Fund,now.AddHours(23),policies.Select(x => x.Authority.DeploymentKey).ToArray()));
        var snapshot = await financial.ReadAsync(plan.Portfolio,token);
        if (preview.FinancialRevision != snapshot.Revision || preview.Value?.Draft.Book is not { } book)
            throw new InvalidOperationException("ES_DAILY.PREVIEW_CHANGED");
        var candidates = (await EsDailyExecutionStage.PreparePoliciesAsync(plan,children,snapshot with { Book = book },
            databases,now,_ => {},token)).ToArray();
        var usage = await UsageAsync(snapshot,token);
        var envelope = EsDailyPaperRoute.CapitalEnvelope(candidates,usage,plan.CapitalPolicy,snapshot.AvailableCash[plan.Fund],plan.MaximumContracts??1);
        var limits = candidates.SelectMany(x => x.SizingAuthority.Limits).Distinct().ToArray();
        Domain.Portfolio.CapacityReservation.Model.CapacityAdmissionModel.ValidateEnvelope(envelope,
            EsDailyPaperRoute.CapitalEnvelope(candidates,usage,plan.CapitalPolicy,snapshot.AvailableCash[plan.Fund],plan.MaximumContracts??1),snapshot.AvailableCash[plan.Fund],0,0,limits,usage);
        return envelope;
    }

    public Task<bool> EnsureAsync(AssignedEsDailyPublicationBundle bundle,EsDailySessionEntityId id,
        DateTime open,DateTime flatten,CancellationToken token,ActivateEsDailySessionCommand? candidate = null)
        => EnsureCoreAsync(bundle,id,open,flatten,token,candidate,false);

    async Task<bool> EnsureCoreAsync(AssignedEsDailyPublicationBundle bundle,EsDailySessionEntityId id,
        DateTime open,DateTime flatten,CancellationToken token,ActivateEsDailySessionCommand? candidate,bool snapshotBootstrap)
    {
        var root = bundle.Root!;
        if (replay is not null && ReplayEvidence is { Retired:true } completed && completed.Session == id) return false;
        var enabled = root.Parameters is EsDailyPortfolioParameterValue { Value.SingleActorExecution.Enabled: true };
        var replayBound = environment.IsEnvironment("Backtesting") && replay is not null && ReferenceEquals(replay.Clock,clock);
        if(snapshotBootstrap)RequireSnapshotBootstrapBinding(id);
        if (!replayBound && (!environment.IsDevelopment() || !File.Exists(EsDailyExecutionPlan.FilePath)))
        {
            if (enabled) throw new InvalidOperationException("ES_DAILY.MISSING_PLAN");
            return false;
        }
        if (running is { } active && active.Id == id && active.Publication == root.Reference)
        {
            // Keep delivering exit frames while entry admission is suspended.
            return false;
        }
        var plan = replayBound ? replay!.Plan ?? throw new InvalidOperationException("BACKTEST.EXECUTION.PLAN_REQUIRED")
            : JsonSerializer.Deserialize<EsDailyExecutionPlan>(await File.ReadAllTextAsync(EsDailyExecutionPlan.FilePath,token))!;
        if(plan.CapitalPolicy is{} capital)
        {
            var scenario=services.GetRequiredService<TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine.EmulatorScenario>();
            if(!capital.IsQualifiedPaperPolicy || replay?.RamSource is null || scenario.CapitalPolicyVersion!=capital.Version ||
               services.GetRequiredService<FuturesCashAccountingPolicy>().Version!=FuturesCashAccountingPolicy.IntradayEsVariationMargin)
                throw new InvalidOperationException("ES_DAILY.STONEX.EXPLICIT_RAM_PAPER_AND_VARIATION_ACCOUNTING_REQUIRED");
        }
        var now = clock.GetUtcNow().UtcDateTime;
        if (!enabled && !(snapshotBootstrap ? replay!.CanBindSession(plan,id,now,open,flatten)
            : plan.CanActivate(id,now,open,flatten,candidate != null,false))) return false;
        if (!plan.Automatic || id.ScopeId != (replayBound ? replay!.RunId : plan.SetId) || id.Contract != plan.Contract || id.Date < plan.FirstSession ||
            id.Date > DateOnly.ParseExact(plan.Contract[2..],"yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture) ||
            now < open.AddHours(-15.5) || now >= flatten && !enabled)
        {
            if (enabled) throw new InvalidOperationException("ES_DAILY.OUTSIDE_PLAN");
            return false;
        }
        await gate.WaitAsync(token);
        try
        {
            if (running is { } current)
            {
                if (current.Id != id) throw new InvalidOperationException("ES_DAILY.PREVIOUS_SESSION_ACTIVE");
                return current.Publication != root.Reference;
            }
            if (!workflow.Enabled || !workflow.OpeningExecutionsEnabled || workflow.LocalDecisionRuntimeEnabled ||
                !workflow.EsDailyOnly || !broker.SupportsAcknowledgedSubmissionRecovery || plan.ExpectedAssignmentRevision <= 0 ||
                bundle.Assignment!.Revision != plan.ExpectedAssignmentRevision + (enabled ? 1 : 0))
                throw new InvalidOperationException("ES_DAILY.PLAN_CONFLICT");
            if (candidate != null && await services.GetRequiredService<IEsDailySessionAdmission>()
                .ActivationRejectionAsync(candidate,token) is { } rejection)
                throw new InvalidOperationException(rejection);
            var original = (await databases.ActorEventSourceDb.ReadEventLogOwnershipPairAsync(plan.PublishedEventId,plan.PublishedEventId,token)).Single();
            if (original.OwnerStream != $"Command.ParameterSetCommand.{plan.SetId:N}" ||
                original.Event.ToDomainEvent() is not ParameterSetVersionPublishedEvent { Version: { } source } ||
                source.Parameters is not EsDailyPortfolioParameterValue value || !enabled && source.Reference != root.Reference)
                throw new InvalidOperationException("ES_DAILY.SOURCE_CHANGED");
            var draft = plan.Draft(value.Value,source.Reference);
            var next = value.Value with { Version = plan.Version + 1, SingleActorExecution = draft };
            var snapshot = await financial.ReadAsync(plan.Portfolio,token);
            var binding = replayBound ? replay!.AccountBinding(plan,snapshot.Book,draft) : plan.BindAccount(options,snapshot.Book,broker,draft);
            var store = new EsDailyStandingGrantStore(tx,binding);
            var until = flatten.AddMinutes(30);
            EsDailyExecutionGrant? grant = await store.FindActiveAsync(plan.Portfolio,plan.GrantId,token);
            var sizingSnapshot=grant is null ? snapshot : EsDailyExecutionStage.WithinStandingGrant(snapshot,grant);
            var policies = (await EsDailyExecutionStage.PreparePoliciesAsync(plan,bundle.Children,sizingSnapshot,databases,now,_ => {},token)).ToArray();
            if (grant == null)
            {
                if (enabled || now >= flatten) throw new InvalidOperationException("ES_DAILY.NO_ACTIVE_GRANT");
                var account = await broker.GetAccountSnapshotAsync(token);
                if (!account.Complete || !account.NewRiskAllowed || account.Positions.Length != 0 || account.Currency != "USD" ||
                    account.AccountAlias != plan.Account || (await broker.ReadSubmissionOwnershipAsync(token)).ExclusiveOwnerActive)
                    throw new InvalidOperationException("ES_DAILY.BROKER_NOT_FLAT");
                var authority = await preparation().PrepareAsync(new() { PortfolioId = plan.Portfolio,
                    Access = new("EsDailyPaper",["PortfolioAdministrator","LedgerConfigure"]) },new(true),token,
                    new(plan.Fund,until,policies.Select(x => x.Authority.DeploymentKey).ToArray()));
                await services.GetRequiredService<DevelopmentTradingPortfolioProvisioner>().ConfigureSessionAsync(plan.Portfolio,authority,token);
                snapshot = await financial.ReadAsync(plan.Portfolio,token);
                policies = (await EsDailyExecutionStage.PreparePoliciesAsync(plan,bundle.Children,snapshot,databases,now,_ => {},token)).ToArray();
                grant = await IssueAsync(store,plan,snapshot,policies,draft,account.CashBalance,until,token);
            }
            if (grant.CapitalPolicy!=plan.CapitalPolicy || grant.Envelope.GrossContracts>(plan.MaximumContracts??1) || grant.ValidUntilUtc != until || grant.OwnerGeneration != plan.OwnerGeneration || grant.PolicyHash != draft.PolicyManifestHash ||
                grant.ExactContract != id.Contract || grant.AuthorityEpoch != snapshot.Epoch || grant.FundId != plan.Fund ||
                grant.DeploymentAuthorities == null || policies.Any(x => !grant.DeploymentAuthorities.Contains(x.Authority)))
                throw new InvalidOperationException("ES_DAILY.GRANT_MISMATCH");
            var deployment = await deployments.FindByPortfolioAsync(source.Reference,token) ?? throw new InvalidOperationException("ES_DAILY.NO_DEPLOYMENT");
            var effects = (EsDailyDeploymentEffects)services.GetRequiredService<IEsDailyDeploymentEffects>();
            var publication = await effects.PublishExecutionAsync(deployment,next,open,token);
            if (enabled && publication != root.Reference) throw new InvalidOperationException("ES_DAILY.PUBLICATION_CONFLICT");
            if (!enabled)
            {
                var scope = bundle.Assignment.Scope;
                var assigned = await parameters.AssignAsync(new() { CommandId = plan.OwnerGeneration,
                    EntityId = new(EsDailyParameterScopeModel.AssignmentId(scope)), Scope = scope,
                    Reference = publication,ExpectedRevision = plan.ExpectedAssignmentRevision },token);
                if (!assigned.Success) throw new InvalidOperationException("ES_DAILY.ASSIGNMENT_FAILED");
                for (var i = 0; ;i++)
                {
                    var observed = (await parameters.AssignmentAsync(scope,token)).Value?.Assignment;
                    if (observed?.Reference == publication && observed.Enabled && observed.Revision == plan.ExpectedAssignmentRevision+1) break;
                    if (i == 200) throw new InvalidOperationException("ES_DAILY.ASSIGNMENT_PENDING");
                    await Task.Delay(100,token);
                }
            }
            var evaluator = new EsDailyPortfolioRiskEvaluator(plan.GrantId,plan.OwnerGeneration,draft.PolicyManifestHash,policies);
            var network = await services.GetRequiredService<NatsConnectionManager>().GetClientAsync(
                services.GetRequiredService<INatsJetStreamProducerOptions>().Url,token);
            Task<EsDailyExecutionSession> Start(CancellationToken ct)
            {
                if (runContexts is null)
                    return EsDailyExecutionSession.StartAsync(draft,grant,Guid.NewGuid(),new EsDailyTradeExecutionCommandContext(supervisor),
                        ActorSystemBootstrap.For(supervisor),broker,identifiers,evaluator,services.GetRequiredService<ILogger<EsDailyTradeExecutionCommandActor>>(),
                        new(databases.ActorEventSourceDb,tx),new(tx,broker),network.Connection,(_,_) => Task.CompletedTask,ct,clock,replay?.Scheduler);
                var host = runContexts.RequireCurrent().ExecutionHost
                    ?? throw new InvalidOperationException("ES_DAILY.PAPER.RESIDENT_EXECUTOR_REQUIRED");
                return EsDailyExecutionSession.StartResidentAsync(host,draft,grant,Guid.NewGuid(),new EsDailyTradeExecutionCommandContext(supervisor),
                    ActorSystemBootstrap.For(supervisor),broker,identifiers,evaluator,services.GetRequiredService<ILogger<EsDailyTradeExecutionCommandActor>>(),
                    new(databases.ActorEventSourceDb,tx),new(tx,broker),network.Connection,(_,_) => Task.CompletedTask,ct,clock,replay!.Scheduler);
            }
            var session = await Start(token);
            var route = new EsDailyPaperRoute(grant,session,policies,id,publication,plan.ExpectedAssignmentRevision+1,clock,logger,databases.ActorEventSourceDb);
            workflow.SubmissionRoute = route;
            var startedOwner = new Active(id,publication,grant,session,flatten,route,Start);
            running = startedOwner;
            // Startup is the first off-path reconciled cash cut. Session startup has
            // already required the normal fresh broker/financial initialization.
            PublishReconciledBrokerCash(startedOwner, await broker.ReadSubmissionCoverageAsync(session.OwnerEpoch,100000,token));
            Failure = null;
            return !enabled;
        }
        catch (Exception error)
        {
            if(snapshotBootstrap&&error is EsDailyExecutionStartupCleanupException failed)failedSnapshotStartupSession=failed.ActualSession;
            Failure = error.GetType().Name;
            logger.LogError(error,"ES Daily paper session preparation failed for {Date}",id.Date);
            throw;
        }
        finally { gate.Release(); }
    }

    async Task<EsDailyExecutionGrant> IssueAsync(EsDailyStandingGrantStore store,EsDailyExecutionPlan plan,
        FinancialAuthorityPreparationSnapshot snapshot,EsDailyPublishedPortfolioRiskPolicy[] policies,
        EsDailySingleActorExecutionProfile profile,decimal cash,DateTime until,CancellationToken token)
    {
        return await IssuePreparedAsync(store,plan,snapshot,policies,profile,cash,until,
            await UsageAsync(snapshot,token),clock.GetUtcNow().UtcDateTime,token);
    }

    public static async Task<EsDailyExecutionGrant> IssuePreparedAsync(EsDailyStandingGrantStore store,EsDailyExecutionPlan plan,
        FinancialAuthorityPreparationSnapshot snapshot,EsDailyPublishedPortfolioRiskPolicy[] policies,
        EsDailySingleActorExecutionProfile profile,decimal cash,DateTime until,CapacityUsed[] usage,DateTime now,CancellationToken token)
    {
        var entity = new FinancialExecutionId(plan.Portfolio,plan.GrantId);
        var command = new IssueEsDailyStandingGrantCommand { CommandId = Guid.NewGuid(), OperationId = plan.GrantId,
            PortfolioId = plan.Portfolio, EntityId = entity,CorrelationId = Guid.NewGuid(),CausationId = Guid.NewGuid(),
            Subject = new(ActorType.Command,IssueEsDailyStandingGrantCommand.Actor,IssueEsDailyStandingGrantCommand.Verb,entity.Format()),
            ExpectedFinancialRevision = snapshot.Revision,RequestedAtUtc = now,ExpiresAtUtc = now.AddMinutes(2),
            Access = new("EsDailyPaper",["PortfolioAdministrator"]),Body = new() { GrantId = plan.GrantId,BookId = plan.Book,
                FundId = plan.Fund,OwnerGeneration = plan.OwnerGeneration,AccountAlias = plan.Account,ExactContract = plan.Contract,
                PolicyHash = profile.PolicyManifestHash,ValidUntilUtc = until, MaximumConsumedIntents = 1000,
                Envelope = EsDailyPaperRoute.CapitalEnvelope(policies,usage,plan.CapitalPolicy,cash,plan.MaximumContracts??1),Authority = snapshot.Book.Funds.Single(x => x.FundId == plan.Fund).Reference,
                DeploymentAuthorities = policies.Select(x => x.Authority).ToArray(),InitialAccountCash = cash,CapitalPolicy=plan.CapitalPolicy } };
        command = command with { InputSha256 = FinancialCanonicalHash.Request(command) };
        return (await store.IssueAsync(command,EsDailyPaperRoute.CapitalEnvelope(policies,usage,plan.CapitalPolicy,cash,plan.MaximumContracts??1),token)).ToCommittedGrant();
    }
}
