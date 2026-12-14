using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Canonical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.TradeSelection;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

public sealed partial class TradeSelectionRuntimeTests
{
    static EsDailyWindow[] ExecutionWindows(EsDailyStrategyKind kind) => kind switch
    {
        EsDailyStrategyKind.MorningBull or EsDailyStrategyKind.MorningBear => [new(570, 660)],
        EsDailyStrategyKind.AfternoonBullFade => [new(810, 900)],
        _ => [new(810, 900), new(900, 945)]
    };

    static async Task<TradeSelectionBinding> PublishEsDailyExecutionCatalogAsync(IServiceProvider services,
        EsDailyStrategyKind kind, int owner, DateTime now, CancellationToken token)
    {
        var definitions = services.GetRequiredService<IContainerInstance>().Resolve<IInstrumentDefinitionStore>();
        var snapshot = (await definitions.GetSnapshotAsync(token))!;
        var product = (await definitions.GetSymbolsAsync(snapshot.Id, TomasAI.IFM.Domain.Reference.Shared.ViewModels.TradeStrategyFamilyType.Futures, token))
            .Single(value => value.Symbol == "ES" && value.Currency == "USD" && value.Exchange == "CME");
        var policy = RiskParameterSet.Default(TimeFrameType.Daily) with { ParameterSetId = Guid.NewGuid() };
        var command = await TradeSelectionFixture.Command(kind == EsDailyStrategyKind.MorningBull ? "LongFuture" : "ShortFuture",
            atUtc: now, contractId: "ES20261218", scopeId: owner, compositionReady: true,
            compositionIntegrationTiming: true, riskPolicy: policy, compositionLifetimeMilliseconds: 30000,
            policyId: owner, esDailyPolicy: EsDailyPolicyIds.For(kind), uniqueCatalog: true, fixtureProductId: product.Id);
        var binding = command.SelectionBinding;
        var database = services.GetRequiredService<IConfigurationDbContext>();
        var effective = now.AddMinutes(-1);
        foreach (var parameter in binding.PipelinePolicies)
        {
            switch (parameter.Kind)
            {
                case CatalogPipelineParameterKind.TradeSelection:
                    await database.InsertTradeSelectionDraftAsync(TradeSelectionPolicy.Read(parameter.PayloadJson), "ES Daily execution fixture", "integration");
                    await database.PublishAsync(StrategyParameterSetKind.TradeSelection, parameter.Id, parameter.Version, effective); break;
                case CatalogPipelineParameterKind.OrderComposition:
                    await database.InsertSelectionConstructionDraftAsync(SelectionConstructionPolicy.Read(parameter.PayloadJson), "ES Daily execution fixture", "integration");
                    await database.PublishAsync(StrategyParameterSetKind.OrderComposition, parameter.Id, parameter.Version, effective); break;
                case CatalogPipelineParameterKind.RiskManagement:
                    await database.InsertRiskManagementDraftAsync(policy, "ES Daily execution fixture", "integration");
                    await database.PublishAsync(StrategyParameterSetKind.RiskManagement, parameter.Id, parameter.Version, effective); break;
                default: throw new InvalidOperationException("Unexpected execution fixture pipeline policy.");
            }
        }
        var qualification = services.GetRequiredService<StrategyCatalogQualification>();
        var remaining = binding.CatalogDefinitions.Select(SelectionCatalogTransport.ToSource).Select(row => row.Definition).ToList();
        // Publish dependencies before dependants, through the real capability/reference qualification.
        while (remaining.Count > 0)
        {
            var ready = remaining.Where(node => !remaining.Any(other => other.Key != node.Key &&
                (node.Parent == other.Key || node.Families.Contains(other.Key) || node.Structures.Contains(other.Key)
                    || node.Variants.Contains(other.Key) || node.Parameters.Any(value => value.ParameterSet == other.Key)))).ToArray();
            Assert.NotEmpty(ready);
            foreach (var node in ready)
            {
                var existing = await database.GetStrategyCatalogAsync(node.Key, token);
                if (existing is null)
                {
                    var hash = await database.InsertStrategyCatalogDraftAsync(node, 0, "integration", token);
                    await qualification.PublishAsync(database, node.Key, hash, effective, "integration", token);
                }
                else Assert.Equal(StrategyCatalogValidation.ContentHash(node), existing.ContentHash);
                remaining.Remove(node);
            }
        }
        return binding;
    }

    static async Task<EsDailyDeploymentDefinition> DeployEsDailyExecutionParametersAsync(IServiceProvider services,
        EsDailySessionEntityId id, string account, int owner,
        IReadOnlyDictionary<EsDailyStrategyKind, EsDailyWorkflowPolicyReference> workflows, CancellationToken token, bool failures = false,
        string morningChoice = "Default")
    {
        var roster = await SeedEsDailyRecordedHistoryAsync(services, id, token, failures, morningChoice);
        var history = (await services.GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailySourceReadStore>()
            .HistoryAsync(id.HistoryId, token))!;
        var eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        DateTime At(int hour, int minute) => TimeZoneInfo.ConvertTimeToUtc(id.Date.ToDateTime(new TimeOnly(hour, minute)), eastern);
        var calendar = services.GetRequiredService<IMarketSessionCalendar>();
        var shortened = TimeZoneInfo.ConvertTime(calendar.GetSession(id.Date).EndUtc, eastern).TimeOfDay < new TimeSpan(16, 0, 0);
        var deployment = new EsDailyDeploymentId(Guid.NewGuid());
        var command = new BeginEsDailyDeploymentCommand
        {
            CommandId = Guid.NewGuid(), EntityId = deployment,
            Subject = new(ActorType.Command, BeginEsDailyDeploymentCommand.Actor, BeginEsDailyDeploymentCommand.Verb, deployment.Format()),
            Request = new()
            {
                SessionId = id,
                Portfolio = new() { ParameterSetId = id.ScopeId, Version = 1, Enabled = true, AccountAlias = account, PortfolioId = owner, FundId = owner },
                Strategies = Enum.GetValues<EsDailyStrategyKind>().Select(kind => EsDailyStrategyParameterSet.Create(kind) with
                { ParameterSetId = Guid.NewGuid(), Version = 1, Kind = kind, EntryWindows = ExecutionWindows(kind), Workflow = workflows[kind] }).ToArray(),
                Filter = new() { ParameterSetId = Guid.NewGuid(), Version = 1 }, GuardSetId = Guid.NewGuid(), GuardVersion = 1,
                GuardCalculation = new() { CommandId = Guid.NewGuid(), EntityId = id.HistoryId, ExpectedRevision = history.Revision,
                    ForecastMonth = new(id.Date.Year, id.Date.Month, 1), ExpectedSessions = roster,
                    Subject = new(ActorType.Command, CalculateEsDailyGuardCommand.Actor, CalculateEsDailyGuardCommand.Verb, id.HistoryId.Format()) },
                Activation = new() { SourceEpoch = Guid.NewGuid(), RthOpenUtc = At(9, 30), FlattenUtc = shortened ? At(12, 45) : At(15, 55), CalendarVersion = "ES.Daily.ExchangeCalendar.v1" }
            }
        };
        var result = await services.GetRequiredService<IActorService>().RequestAsync<BeginEsDailyDeploymentCommand, EsDailyDeploymentId>(command, token);
        Assert.True(result.Success, result.ErrorMessage);
        var store = services.GetRequiredService<EsDailyDeploymentStore>();
        while (true)
        {
            var state = await store.ReadAsync(deployment, token);
            if (state?.Receipt.Phase == EsDailyDeploymentPhase.Activated) return state;
            await Task.Delay(50, token);
        }
    }
}
