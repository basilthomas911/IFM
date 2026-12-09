using System.Collections.Immutable;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

/// <summary>Explicit technical policy qualification. The two-percent budget and
/// cost inputs below are test choices, not approved production defaults.</summary>
public sealed class EsDailyStopRiskPolicyTests
{
    static readonly DateTime At = new(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc);
    static EsDailyEntryEvidence Evidence(EsDailyStrategyKind kind) => new() {
        DecisionEventLogId = 31, DecisionStreamVersion = 2, DecisionSourceEventId = new("1516d0ab-9b72-48f3-b9fb-0ffb785222b4"),
        SourceEpoch = new("83f9fb4d-7770-4881-839a-f11261814e54"),
        SessionId = new(new("83f9fb4d-7770-4881-839a-f11261814e54"), new(2026,11,4), "ES20261218", "technical-risk-qualification"),
        Decision = new() { Id = new("49040f03-f442-4f02-8b99-5660adbb19d4"), Policy = EsDailyPolicyIds.For(kind), Accepted = true,
            TradeDirection = kind == EsDailyStrategyKind.MorningBull ? 1 : -1, WaveDirection = 1, DcOrdinal = 1,
            DcNs = (At.AddMinutes(-1) - DateTime.UnixEpoch).Ticks * 100, SignalOrdinal = 2,
            SignalNs = (At - DateTime.UnixEpoch).Ticks * 100, Threshold = 15, TrailDistance = 15 } };
    static RiskUnitResult Unit(EsDailyStrategyKind kind, RiskSizingPolicy policy, EsDailyEntryEvidence evidence)
    {
        // Same genuine recorded BBO as the unchanged-policy rejection regression.
        using var original = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "es-20261104-risk-quote.json")));
        var quote = original.RootElement;
        var bid = quote.GetProperty("BidNanounits").GetInt64()/1_000_000_000m;
        var ask = quote.GetProperty("AskNanounits").GetInt64()/1_000_000_000m;
        int sign = kind == EsDailyStrategyKind.MorningBull ? 1 : -1;
        var leg = new RiskLegInput("ES20261218", "ES20261218", true, false, 0, sign, 50, (bid+ask)/2, 0,0,0,1,0,0,0);
        return EsDailyStopRiskModel.Calculate([leg], sign>0?ask:-bid, 5, 1, 0, 755, 1505, policy, evidence);
    }
    [Theory]
    [InlineData(EsDailyStrategyKind.MorningBull)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension)]
    public void Fifteen_point_stop_charge_keeps_stress_visible_and_normal_cash_caps_and_one_percent_rejection(EsDailyStrategyKind kind)
    {
        var technical = new EsDailyStopRiskPolicy(1, .02m, 2, 2);
        var draft = EsDailyExecutionCatalog.Create(kind, 42, stopRiskPolicy: technical);
        var parameters = draft.Risk; parameters.Validate();
        Assert.Equal(2, parameters.SchemaVersion); Assert.Equal(2, parameters.Version);
        var descriptor = draft.Definitions.Single(x=>x.Key.Kind==TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Deployment)
            .PipelineParameters.Single(x=>x.Kind==TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogPipelineParameterKind.RiskManagement);
        Assert.Equal(parameters.Version, descriptor.Version); Assert.Equal(parameters.Hash(), descriptor.Hash);
        var composition = draft.Definitions.Single(x=>x.Key.Kind==TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.ParameterSet);
        Assert.Equal(1,composition.Settings.GetProperty("VariantRules")[0].GetProperty("BaseParameters").GetProperty("FeePerContract").GetDecimal());
        Assert.Equal(1,parameters.FeePerGrossContract);
        var unit = Unit(kind, parameters.Sizing(), Evidence(kind));
        Assert.Equal(76042.50m, unit.ScenarioLoss); Assert.Null(unit.MaximumLoss);
        Assert.Equal(15, unit.InitialTrailingStopDistance); Assert.Equal(25, unit.ExecutionAllowanceUsd);
        Assert.Equal(2, unit.RoundTripCommissionUsd); Assert.Equal(777, unit.LossCharge);
        var authority = new RiskSizingAuthority(101,701,draft.Activation.DeploymentKeys.Single(),"ES",50000,50000,1000,[],[],At,At.AddSeconds(10),"Emulator");
        var funding = new RiskQuantityFunding(1,25000,25000,1,1000,new() { EvidenceId=Guid.NewGuid(),Version=1,
            ContentHash=parameters.Hash(),Source="explicit-technical-margin",Environment="Emulator",ObservedAtUtc=At,ValidUntilUtc=authority.ValidUntilUtc });
        var template = RiskSizingModel.Requirements(unit,authority,funding);
        authority = authority with { Limits=template.Exposures.Select(x=>new CapacityLimit(x.ScopeKind,x.ScopeKey,x.Measure,x.Unit,1_000_000_000)).ToImmutableArray() };
        var approved = RiskSizingModel.Calculate(unit,parameters.Sizing(),authority,10,[funding],1);
        Assert.Equal(1, approved.StrategyUnits); Assert.Equal(777, approved.Requirements!.LossCharge);
        Assert.Equal(25000,approved.Requirements.MarginRequirement); Assert.Equal(1,approved.Requirements.FeeReserve);
        Assert.Equal(0,RiskSizingModel.Calculate(unit, parameters.Sizing() with { PerTradeRiskFraction=.01m },authority,10,[funding],1).StrategyUnits);
        Assert.Equal(0,RiskSizingModel.Calculate(unit,parameters.Sizing(),authority with { AvailableCash=25000 },10,[funding],1).StrategyUnits);
        var limited=authority with { Limits=authority.Limits.Select(x=>x.Measure==CapacityMeasure.Margin?x with { Maximum=24000 }:x).ToImmutableArray() };
        Assert.Equal(0,RiskSizingModel.Calculate(unit,parameters.Sizing(),limited,10,[funding],1).StrategyUnits);
        Assert.Equal(unit,MessagePackSerializer.Deserialize<RiskUnitResult>(MessagePackSerializer.Serialize(unit)));
    }
    [Fact]
    public void Policy_is_explicit_versioned_and_missing_or_changed_frozen_stop_fails()
    {
        var old=EsDailyExecutionCatalog.Create(EsDailyStrategyKind.MorningBull,42).Risk;
        Assert.DoesNotContain("FuturesLossBasis",old.Serialize());
        Assert.Equal(old.Hash(),RiskParameterSet.Read(old.Serialize()).Hash());
        var authoring=new EsDailyStopRiskPolicy(1,.02m,2,2);
        var current=EsDailyExecutionCatalog.Create(EsDailyStrategyKind.MorningBull,42,stopRiskPolicy:authoring).Risk;
        Assert.NotEqual(old.ParameterSetId,current.ParameterSetId); Assert.NotEqual(old.Hash(),current.Hash());
        Assert.Equal(current.Hash(),RiskParameterSet.Read(current.Serialize()).Hash());
        Assert.Throws<ArgumentException>(()=>(current with { FuturesExecutionAllowanceTicks=null }).Validate());
        var evidence=Evidence(EsDailyStrategyKind.MorningBull);
        Assert.Throws<RiskCalculationException>(()=>Unit(EsDailyStrategyKind.MorningBull,current.Sizing(),evidence with { Decision=evidence.Decision with { TrailDistance=10 } }));
        Assert.Throws<RiskCalculationException>(()=>Unit(EsDailyStrategyKind.MorningBull,current.Sizing(),evidence with { Decision=evidence.Decision with { Accepted=false } }));
        var command=new ExecuteRiskManagementPipelineCommand { EsDailyStopEvidence=evidence,Policy=current.Sizing() };
        var restored=MessagePackSerializer.Deserialize<ExecuteRiskManagementPipelineCommand>(MessagePackSerializer.Serialize(command));
        Assert.Equal(evidence,restored.EsDailyStopEvidence); Assert.Equal(current.Sizing(),restored.Policy);
    }
}

