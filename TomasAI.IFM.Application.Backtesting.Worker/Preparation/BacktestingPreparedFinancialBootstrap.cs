using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

public sealed record BacktestingResidentExecutionIntent(Guid GrantId,Guid OwnerGeneration,DateOnly FirstSession,string Contract);
public sealed record BacktestingPreparedFinancialState(EsDailyExecutionPlan Plan,AssignedEsDailyPublicationBundle AssignedBundle,
    BacktestingParameterPublicationAssociation PublicationAssociation,EsDailyDeploymentDefinition AssignedDeployment,
    ReplayPortfolioFinancialReadiness Readiness,ImmutableArray<EsDailyPublishedPortfolioRiskPolicy> Policies,
    ImmutableArray<EsDailyAuthorizedSnapshotProjection> Configurations);

/// <summary>One explicit normal publication/opening/readback operation in the caller's genuine business frame.
/// Returns observed configuration and accounting data; it never primes native data, activates Paper or declares Ready.</summary>
public sealed class BacktestingPreparedFinancialBootstrap(IServiceProvider services,ReplayTimeProvider clock,ReplayCausalBarrier barrier)
{
    readonly object gate=new();string? inputHash;Task<BacktestingPreparedFinancialState>? preparation;

    /// <summary>Registration only. The same opening capability is installed in both normal containers.</summary>
    public static void Install(IServiceCollection services,Container container,ReplayTimeProvider clock,
        ReplayCausalBarrier barrier,ReplayPortfolioFinancialInput input)
    {
        if(clock.Identity!=barrier.Identity || services.Any(s=>s.ServiceType==typeof(IBacktestingOpeningCapitalAuthority)
            ||s.ServiceType==typeof(ReplayOpeningCapitalAuthority)) || container.GetCurrentRegistrations().Any(r=>r.ServiceType==typeof(IBacktestingOpeningCapitalAuthority)))
            throw new InvalidOperationException("BACKTEST.PREPARED_FINANCIAL.UNBOUND_OWNED_REGISTRATION_REQUIRED");
        var authority=new ReplayOpeningCapitalAuthority(clock,barrier,ReplayPortfolioFinancialPreparation.CreateGrant(input));
        services.AddSingleton(authority);services.AddSingleton<IBacktestingOpeningCapitalAuthority>(authority);
        container.RegisterInstance<IBacktestingOpeningCapitalAuthority>(authority);
        services.AddSingleton(provider=>ActivatorUtilities.CreateInstance<ReplayPortfolioFinancialPreparation>(provider,clock,barrier,
            new Func<bool>(()=>ActorSystemBootstrap.For(provider.GetRequiredService<IActorSupervisor>()).BusinessIsActive),authority));
        services.AddSingleton(provider=>new BacktestingPreparedFinancialBootstrap(provider,clock,barrier));
    }

    public Task<BacktestingPreparedFinancialState> PrepareAsync(BacktestingPreparedResidentContext prepared,
        ReplayPortfolioFinancialInput input,BeginEsDailyDeploymentCommand command,BacktestingResidentExecutionIntent intent,
        EsDailyBoundFundingRecipe funding,string snapshotNamespace,CancellationToken token)
    {
        RequireCurrent();ValidateInput(prepared,input,command,intent,snapshotNamespace);
        var hash=EsDailyDeploymentCommands.Hash(new{prepared.PreparedSessionId,prepared.Revision,prepared.PayloadSha256,input,command,intent,funding,snapshotNamespace});
        lock(gate)
        {
            if(preparation is not null){if(hash!=inputHash)throw new InvalidOperationException("BACKTEST.PREPARED_FINANCIAL.ONE_EXACT_PREPARATION_REQUIRED");return preparation;}
            inputHash=hash;return preparation=PrepareCoreAsync(prepared,input,command,intent,funding,token);
        }
    }

    public static void ValidateInput(BacktestingPreparedResidentContext prepared,ReplayPortfolioFinancialInput input,
        BeginEsDailyDeploymentCommand command,BacktestingResidentExecutionIntent intent,string snapshotNamespace)
    {
        ArgumentNullException.ThrowIfNull(prepared);ArgumentNullException.ThrowIfNull(command);ArgumentNullException.ThrowIfNull(intent);
        ReplayPortfolioFinancialPreparation.Validate(input);
        if(prepared.PreparedSessionId==Guid.Empty||prepared.Revision<=0||intent.GrantId==Guid.Empty||intent.OwnerGeneration==Guid.Empty
            ||input.Baseline.Assignments.Length!=4||command.Request.Portfolio.PortfolioId!=input.Baseline.Portfolio.PortfolioId
            ||command.Request.Portfolio.FundId!=input.Baseline.Fund.FundId
            ||intent.FirstSession!=prepared.SessionDate||input.ValueDate!=prepared.SessionDate||command.Request.SessionId.Date!=prepared.SessionDate
            ||intent.Contract!=command.Request.SessionId.Contract||command.Request.Portfolio.AccountAlias!=input.Baseline.Ledger.Book!.ExecutionAccountReference
            ||command.Request.PreparedConfiguration is null||command.Request.PreparedConfiguration.CaseSha256!=input.FrozenInputSha256
            ||string.IsNullOrWhiteSpace(snapshotNamespace))
            throw new InvalidDataException("BACKTEST.PREPARED_FINANCIAL.EXPLICIT_CURRENT_INPUT_REQUIRED");
    }

    async Task<BacktestingPreparedFinancialState> PrepareCoreAsync(BacktestingPreparedResidentContext prepared,
        ReplayPortfolioFinancialInput input,BeginEsDailyDeploymentCommand command,BacktestingResidentExecutionIntent intent,
        EsDailyBoundFundingRecipe funding,CancellationToken token)
    {
        var scope=services.GetRequiredService<IEsDailyPreparedDeploymentScope>() as BacktestingPreparedDeploymentScope
            ??throw new InvalidOperationException("BACKTEST.PREPARED_FINANCIAL.ACTUAL_PREPARED_SCOPE_REQUIRED");
        scope.RequireCurrent(command.Request);
        var assigned=await new BacktestingPreparedDeploymentBootstrap(services,clock,scope).ImportAsync(command,TimeSpan.FromSeconds(30),token).ConfigureAwait(false);
        RequireCurrent();
        var authority=services.GetRequiredService<ReplayOpeningCapitalAuthority>();
        if(!ReferenceEquals(authority,services.GetRequiredService<IContainerInstance>().Resolve<IBacktestingOpeningCapitalAuthority>()))
            throw new InvalidOperationException("BACKTEST.PREPARED_FINANCIAL.OPENING_OWNER_CONTAINER_SPLIT");
        var opening=await services.GetRequiredService<ReplayPortfolioFinancialPreparation>().PrepareAsync(input,token).ConfigureAwait(false);
        RequireCurrent();
        var databases=services.GetRequiredService<IDbContextFactory>();var account=input.Baseline.Ledger.Book!.ExecutionAccountReference;
        var parameterScope=EsDailyParameterScopeModel.Create(account,opening.FundId,opening.PortfolioId);
        var owning=await services.GetRequiredService<IParameterSetsApi>().AssignedEsDailyBundleAsync(parameterScope,token).ConfigureAwait(false);
        if(!owning.Success||owning.Value is not{Failure:AssignedEsDailyBundleFailure.None,Assignment:{Enabled:true} assignment,Root:{Status:ParameterVersionStatus.Published} root} bundle
            ||assignment.Reference!=root.Reference||assignment.Scope!=parameterScope||root.Parameters is not EsDailyPortfolioParameterValue
            ||root.Reference.SetId!=assigned.Request.Portfolio.ParameterSetId||root.Reference.SetId!=assigned.Request.SessionId.ScopeId
            ||assigned.Request.SessionId.ScopeId!=clock.Identity.RunId)
            throw new InvalidOperationException("BACKTEST.PREPARED_FINANCIAL.GENUINE_ASSIGNED_SOURCE_SCOPE_REQUIRED");
        var publishCommand=EsDailyDeploymentCommands.Operation(assigned.Id,$"publish/{root.Reference.SetId:N}/{root.Reference.Version}");
        var stream=$"Command.ParameterSetCommand.{root.Reference.SetId:N}";
        var originals=await databases.ActorEventSourceDb.FindAggregateEventsAsync(stream,publishCommand,token).ConfigureAwait(false);
        var published=originals.Where(r=>BacktestingParameterPublicationAssociation.IsPublicationType(r.EventTypeName))
            .Select(r=>new{Original=r,Fact=BacktestingParameterPublicationAssociation.ReadFact(r)})
            .SingleOrDefault(p=>p.Fact.CommandId==publishCommand&&p.Fact.Version?.Reference==root.Reference)
            ??throw new InvalidOperationException("BACKTEST.PREPARED_FINANCIAL.ACTUAL_ORIGINAL_PUBLICATION_REQUIRED");
        var pair=(await databases.ActorEventSourceDb.ReadEventLogOwnershipPairAsync(published.Original.EventVersion,published.Original.EventVersion,token).ConfigureAwait(false)).Single();
        var association=BacktestingParameterPublicationAssociation.Require(published.Original,pair,publishCommand,root.Reference);
        var pins=new List<EsDailyRiskPin>();
        foreach(var kind in Enum.GetValues<EsDailyStrategyKind>())
        {
            var strategy=bundle.Children.Select(c=>c.Parameters).OfType<EsDailyStrategyParameterValue>().Single(s=>s.Value.Kind==kind).Value;
            var key=strategy.Workflow?.Deployment??throw new InvalidDataException("BACKTEST.PREPARED_FINANCIAL.ACTUAL_WORKFLOW_REQUIRED");
            var actual=await databases.ConfigurationDb.GetStrategyCatalogAsync(key,token).ConfigureAwait(false);
            if(!EsDailyPolicyIds.IsExecutionDeployment(kind,key)||actual?.Status!=CatalogLifecycleStatus.Published||actual.Definition.Key!=key)
                throw new InvalidOperationException("BACKTEST.PREPARED_FINANCIAL.ACTUAL_CATALOG_READBACK_REQUIRED");
            var risk=actual.Definition.PipelineParameters.Single(p=>p.Kind==CatalogPipelineParameterKind.RiskManagement);
            pins.Add(new(kind,key.Id,key.Version,risk.Id,risk.Version,risk.Hash));
        }
        var book=await databases.PortfolioDb.ReadBookAsync(opening.PortfolioId,token).ConfigureAwait(false)
            ??throw new InvalidOperationException("BACKTEST.PREPARED_FINANCIAL.ACTUAL_BOOK_READBACK_REQUIRED");
        if(book.BookId!=opening.BookId||book.Environment!="Emulator"||book.Currency!="USD"||!book.MigrationQualified
            ||book.ExecutionAccountReference!=account)
            throw new InvalidDataException("BACKTEST.PREPARED_FINANCIAL.ACTUAL_QUALIFIED_BOOK_SCOPE_REQUIRED");
        var plan=new EsDailyExecutionPlan(account,opening.PortfolioId,opening.FundId,root.Reference.SetId,root.Reference.Version,
            root.Reference.PayloadSha256,association.ActualEventLogId,intent.FirstSession,intent.Contract,pins.ToArray(),intent.GrantId,
            intent.OwnerGeneration,book.BookId,book.ExecutionAccountReference){Automatic=true,ExpectedAssignmentRevision=assignment.Revision};
        var authoritySnapshot=await services.GetRequiredService<FinancialAuthorityPreparationStore>().ReadAsync(opening.PortfolioId,token).ConfigureAwait(false);
        var policies=await EsDailyExecutionStage.PreparePoliciesAsync(plan,bundle.Children,authoritySnapshot,databases,clock.GetUtcNow().UtcDateTime,_=>{},token).ConfigureAwait(false);
        var cut=LogicalNow();
        if(!EsDailyFundingRecipeContract.IsEffective(funding,cut))throw new InvalidDataException("BACKTEST.PREPARED_FINANCIAL.FUNDING_NOT_EFFECTIVE");
        await services.GetRequiredService<EsDailySnapshotPreparationOwner>().RefreshAsync(intent.Contract,prepared.SessionDate,token).ConfigureAwait(false);
        RequireCurrent();if(LogicalNow()!=cut)throw new InvalidOperationException("BACKTEST.PREPARED_FINANCIAL.LOGICAL_CUT_CHANGED");
        var configurations=services.GetRequiredService<EsDailySnapshotPreparationMemory>().ReadRetained(intent.Contract,prepared.SessionDate,cut);
        var limits=services.GetRequiredService<EsDailyCanonicalLimits>();var fundingHash=EsDailyCanonical.Hash(EsDailyFundingRecipeContract.Metadata(funding),limits);
        var latest=configurations.LastOrDefault();
        if(policies.Count!=4||latest?.WorkflowTargets is not{Count:4} targets||targets.Values.Any(t=>
            !t.Extensions.TryGetValue(EsDailyFundingRecipeContract.ExtensionKey,out var actual)||EsDailyCanonical.Hash(actual,limits)!=fundingHash))
            throw new InvalidDataException("BACKTEST.PREPARED_FINANCIAL.ACTUAL_CONFIGURATION_FUNDING_REQUIRED");
        return new(plan,bundle,association,assigned,opening,policies.ToImmutableArray(),configurations);
    }

    long LogicalNow()=>checked((clock.GetUtcNow().UtcDateTime.Ticks-DateTime.UnixEpoch.Ticks)*100);
    void RequireCurrent()
    {
        if(clock.Identity!=barrier.Identity||clock.ReplayFrameId is not{} frame
            ||!ActorSystemBootstrap.For(services.GetRequiredService<IActorSupervisor>()).BusinessIsActive)
            throw new InvalidOperationException("BACKTEST.PREPARED_FINANCIAL.ACTUAL_BUSINESS_FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity,frame);
    }
}
