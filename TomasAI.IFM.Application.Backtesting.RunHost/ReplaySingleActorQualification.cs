using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Application.TradeBroker.Contracts;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>The first published bundle prepares policy authority; only its explicitly funded successor activates.</summary>
public sealed class ReplaySingleActorActivationGate(Guid scope) : IEsDailyDeploymentActivationGate
{
    public bool DeferActivation(EsDailyDeploymentDefinition current) => current.Request.Portfolio.ParameterSetId == scope
        && current.Request.Portfolio.Version == 1 && current.Receipt.Phase == EsDailyDeploymentPhase.Assigned;
}

public static class ReplaySingleActorQualification
{
    public const string MorningBullProfit = "MorningBullProfit.SingleActor.v1";
    public const string MorningBullLoss = "MorningBullLoss.SingleActor.v1";
    public const string MorningBearProfit = "MorningBearProfit.SingleActor.v1";
    public const string MorningBearLoss = "MorningBearLoss.SingleActor.v1";
    public const string AfternoonBullFadeProfit = "AfternoonBullFadeProfit.SingleActor.v1";
    public const string AfternoonBullFadeLoss = "AfternoonBullFadeLoss.SingleActor.v1";
    public const string AfternoonBearExtensionProfit = "AfternoonBearExtensionProfit.SingleActor.v1";
    public const string AfternoonBearExtensionLoss = "AfternoonBearExtensionLoss.SingleActor.v1";
    public const string AfternoonBullFadeProfitQualified = "AfternoonBullFadeProfit.SingleActor.v2";
    public const string AfternoonBullFadeLossQualified = "AfternoonBullFadeLoss.SingleActor.v2";
    public const string AfternoonBearExtensionProfitQualified = "AfternoonBearExtensionProfit.SingleActor.v2";
    public const string AfternoonBearExtensionLossQualified = "AfternoonBearExtensionLoss.SingleActor.v2";
    public static bool RequiresQualifiedPressure(string? name)=>name is AfternoonBullFadeProfitQualified or AfternoonBullFadeLossQualified or AfternoonBearExtensionProfitQualified or AfternoonBearExtensionLossQualified;
    public static bool IsAfternoon(string? name)=>name is AfternoonBullFadeProfit or AfternoonBullFadeLoss or AfternoonBearExtensionProfit or AfternoonBearExtensionLoss || RequiresQualifiedPressure(name);
    public static bool IsMorningBear(string? name)=>name is MorningBearProfit or MorningBearLoss;
    public static bool IsSupported(string? name)=>name is MorningBullProfit or MorningBullLoss || IsMorningBear(name) || IsAfternoon(name);
    public static void ValidateFunding(decimal capital,decimal margin,int contracts,decimal fraction,decimal lossBudget)
    {
        if(margin!=25000 || contracts!=1 || capital!=2*margin*contracts || fraction!=.05m || lossBudget!=2500)
            throw new InvalidDataException("BACKTEST.EXECUTION.EXPLICIT_TWICE_MARGIN_FUNDING_REQUIRED");
    }
    public static string? ExpectedPolicy(string? name)=>name switch
    {
        MorningBullProfit or MorningBullLoss=>EsDailyPolicyIds.Morning,
        MorningBearProfit or MorningBearLoss=>EsDailyPolicyIds.MorningBear,
        AfternoonBullFadeProfit or AfternoonBullFadeLoss or AfternoonBullFadeProfitQualified or AfternoonBullFadeLossQualified=>EsDailyPolicyIds.BullFade,
        AfternoonBearExtensionProfit or AfternoonBearExtensionLoss or AfternoonBearExtensionProfitQualified or AfternoonBearExtensionLossQualified=>EsDailyPolicyIds.BearExtension,
        _=>null
    };
    public static bool MatchesOutcome(string? name,decimal net,string? exitReason)=>name switch
    {
        MorningBullProfit=>net>0 && exitReason=="PLAN.ES_DAILY.NATIVE_EXTENSION",
        MorningBullLoss=>net<0 && exitReason=="PLAN.ES_DAILY.TRAILING_STOP",
        MorningBearProfit=>net>0 && exitReason=="PLAN.ES_DAILY.NATIVE_EXTENSION",
        MorningBearLoss=>net<0 && exitReason=="PLAN.ES_DAILY.TRAILING_DRAWDOWN",
        AfternoonBullFadeProfit or AfternoonBearExtensionProfit or AfternoonBullFadeProfitQualified or AfternoonBearExtensionProfitQualified=>net>0 && exitReason=="PLAN.ES_DAILY.PRICE_TARGET",
        AfternoonBullFadeLoss or AfternoonBearExtensionLoss or AfternoonBullFadeLossQualified or AfternoonBearExtensionLossQualified=>net<0 && exitReason=="PLAN.ES_DAILY.TRAILING_STOP",
        _=>false
    };

    public static async Task PrepareAsync(ReplayApplicationSession session, string contract,
        Func<string,Guid> identity, CancellationToken token)
    {
        var services=session.Services;
        var binding=services.GetRequiredService<EsDailyReplayExecutionBinding>();
        var clock=session.Clock;
        var coordinator=services.GetRequiredService<EsDailySessionCoordinator>();
        var parameters=services.GetRequiredService<IParameterSetsApi>();
        var databases=services.GetRequiredService<IDbContextFactory>();
        var tx=services.GetRequiredService<IPostgresEventTransaction>();
        var source=databases.ActorEventSourceDb;
        var scope=EsDailyParameterScopeModel.Create(binding.Account,binding.Fund,binding.Portfolio);
        var bundle=await coordinator.ReadAssignedBundleAsync(scope,token);
        var root=bundle.Root ?? throw new InvalidOperationException("BACKTEST.EXECUTION.ROOT_MISSING");
        if (root.Parameters is not EsDailyPortfolioParameterValue value || value.Value.Version != 1 ||
            root.Reference.SetId != binding.RunId || bundle.Assignment is not { Enabled:true } assignment)
            throw new InvalidOperationException("BACKTEST.EXECUTION.PREPARATION_ROOT_MISMATCH");
        var deployments=services.GetRequiredService<EsDailyDeploymentStore>();
        var original=await deployments.FindByPortfolioAsync(root.Reference,token)
            ?? throw new InvalidOperationException("BACKTEST.EXECUTION.DEPLOYMENT_MISSING");
        var existing=await services.GetRequiredService<EsDailySourceReadStore>().SessionAsync(original.Request.SessionId,token);
        if (original.Receipt.Phase != EsDailyDeploymentPhase.Assigned || existing is not null)
            throw new InvalidOperationException("BACKTEST.EXECUTION.ALREADY_ACTIVATED");
        var publicationCommand=EsDailyDeploymentCommands.Operation(original.Id,$"publish/{root.Reference.SetId:N}/{root.Reference.Version}");
        var rows=await source.FindAggregateEventsAsync($"Command.ParameterSetCommand.{root.Reference.SetId:N}",publicationCommand,token);
        var publication=rows.Single(row => row.ToDomainEvent() is ParameterSetVersionPublishedEvent { Version: {} published }
            && published.Reference == root.Reference);
        var pins=new List<EsDailyRiskPin>();
        foreach (var child in bundle.Children.Select(x => x.Parameters).OfType<EsDailyStrategyParameterValue>())
        {
            var key=child.Value.Workflow!.Deployment;
            var catalog=await databases.ConfigurationDb.GetStrategyCatalogAsync(key,token)
                ?? throw new InvalidOperationException("BACKTEST.EXECUTION.CATALOG_MISSING");
            var risk=catalog.Definition.PipelineParameters.Single(x => x.Kind == CatalogPipelineParameterKind.RiskManagement);
            pins.Add(new(child.Value.Kind,key.Id,key.Version,risk.Id,risk.Version,risk.Hash));
        }
        var financial=services.GetRequiredService<FinancialAuthorityPreparationStore>();
        var snapshot=await financial.ReadAsync(binding.Portfolio,token);
        var until=original.Request.Activation.FlattenUtc.AddMinutes(30);
        var now=clock.GetUtcNow().UtcDateTime;
        var scopeAccess=new FinancialReadScope { PortfolioId=binding.Portfolio,Access=new("Backtesting single actor session",["PortfolioAdministrator","LedgerConfigure"]) };
        var prepared=await services.GetRequiredService<SimpleInjector.Container>().GetInstance<FinancialAuthorityPreparation>()
            .PrepareAsync(scopeAccess,new(true),token,new(binding.Fund,until,pins.Select(x => new CatalogKey(StrategyCatalogKind.Deployment,x.DeploymentId,x.Version)).ToArray()));
        if (prepared.Value?.Draft is not { Action:LedgerConfigurationAction.RefreshAuthority,Book:{} sessionBook } sessionDraft ||
            sessionBook.AuthorityEpoch <= 0 || sessionBook.Funds.Single(x => x.FundId==binding.Fund).Deployments.Length != 4)
            throw new InvalidOperationException("BACKTEST.EXECUTION.SESSION_AUTHORITY_NOT_PREPARED");
        var authorityOperation=identity("single-actor/session-authority");
        var authorityCommand=new ConfigureLedgerCommand { CommandId=authorityOperation,OperationId=authorityOperation,PortfolioId=binding.Portfolio,
            EntityId=new(binding.Portfolio),Subject=new(ActorType.Command,ConfigureLedgerCommand.Actor,ConfigureLedgerCommand.Verb,binding.Portfolio.ToString()),
            ExpectedFinancialRevision=prepared.FinancialRevision,RequestedAtUtc=now,ExpiresAtUtc=now.AddMinutes(2),PostEvents=true,
            CorrelationId=authorityOperation,CausationId=authorityOperation,Access=scopeAccess.Access!,
            Body=sessionDraft with { Reason="Prepare exact four-policy standing authority for the controlled ES/Daily session" } };
        authorityCommand=authorityCommand with { InputSha256=FinancialCanonicalHash.Request(authorityCommand) };
        MessageOrigins.ForPublication(authorityCommand,clock);
        var configured=await services.GetRequiredService<IPortfolioFinancialApi>().ConfigureAsync(authorityCommand,token);
        if (!configured.Success) throw new InvalidOperationException("BACKTEST.EXECUTION.SESSION_AUTHORITY_REJECTED:"+configured.ErrorMessage);
        snapshot=await financial.ReadAsync(binding.Portfolio,token);
        var plan=new EsDailyExecutionPlan(binding.Account,binding.Portfolio,binding.Fund,root.Reference.SetId,
            root.Reference.Version,root.Reference.PayloadSha256,publication.EventVersion,original.Request.SessionId.Date,
            contract,pins.ToArray(),identity("single-actor/grant"),identity("single-actor/owner"),snapshot.Book.BookId,
            snapshot.Book.ExecutionAccountReference) { Automatic=true,ExpectedAssignmentRevision=assignment.Revision };
        binding.Bind(plan);
        var draft=plan.Draft(value.Value,root.Reference);
        var policies=(await EsDailyExecutionStage.PreparePoliciesAsync(plan,bundle.Children,snapshot,databases,now,_ => {},token)).ToArray();
        var usage=await new FinancialQueryStore(tx,timeProvider:clock).ReadAsync(new FinancialReadScope {
            PortfolioId=binding.Portfolio,Access=new("Backtesting single actor preparation",["PortfolioAdministrator"])
        },new GetCapacityUsageRequest(),token);
        if (usage.Value is null || usage.FinancialRevision != snapshot.Revision)
            throw new InvalidOperationException("BACKTEST.EXECUTION.CAPACITY_CHANGED");
        var broker=services.GetRequiredService<SimpleInjector.Container>().GetInstance<ITradeBroker>();
        var account=await broker.GetAccountSnapshotAsync(token);
        if (!account.Complete || account.Positions.Length != 0 || !account.NewRiskAllowed || account.AccountAlias != binding.Account)
            throw new InvalidOperationException("BACKTEST.EXECUTION.ACCOUNT_NOT_FLAT");
        await EsDailyPaperOwner.IssuePreparedAsync(new EsDailyStandingGrantStore(tx,binding.AccountBinding(plan,snapshot.Book,draft)),
            plan,snapshot,policies,draft,account.CashBalance,until,
            usage.Value.Scopes,now,token);
        var next=new EsDailyDeploymentId(identity("single-actor/deployment"));
        var command=new BeginEsDailyDeploymentCommand {
            CommandId=identity("single-actor/deployment/begin"),EntityId=next,
            Subject=new(ActorType.Command,BeginEsDailyDeploymentCommand.Actor,BeginEsDailyDeploymentCommand.Verb,next.Format()),
            Request=original.Request with { Portfolio=value.Value with { Version=2,SingleActorExecution=draft },
                ExpectedAssignmentRevision=assignment.Revision }
        };
        var result=await services.GetRequiredService<IActorService>().RequestAsync<BeginEsDailyDeploymentCommand,EsDailyDeploymentId>(command,token);
        if (!result.Success) throw new InvalidOperationException("BACKTEST.EXECUTION.ACTIVATION_REJECTED:"+result.ErrorMessage);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromMinutes(2));
        while ((await deployments.ReadAsync(next,deadline.Token))?.Receipt.Phase != EsDailyDeploymentPhase.Activated)
            await Task.Delay(20,deadline.Token);
        var assigned=await coordinator.ReadAssignedBundleAsync(scope,token);
        if (assigned.Root?.Parameters is not EsDailyPortfolioParameterValue { Value.SingleActorExecution.Enabled:true }
            || assigned.Assignment?.Revision != assignment.Revision+1)
            throw new InvalidOperationException("BACKTEST.EXECUTION.ASSIGNMENT_NOT_OBSERVED");
        await coordinator.ResolveAsync(binding.Account,binding.Fund,binding.Portfolio,contract,original.Request.SessionId.Date,token,currentInput:true);
        if (!services.GetRequiredService<EsDailyPaperOwner>().Ready)
            throw new InvalidOperationException("BACKTEST.EXECUTION.OWNER_NOT_ARMED");
    }
}
