using System.Text.Json;
using System.Collections.Immutable;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record EsDailyExecutionDraft(TradeSelectionParameterSet Selection, SelectionConstructionPolicy Construction,
    RiskParameterSet Risk, TradeSelectionActivation Activation, StrategyCatalogDefinition[] Definitions)
{
    public EsDailyWorkflowPolicyReference Reference => new(Activation.ParameterSetId,Activation.Version,Activation.Hash(),Activation.DeploymentKeys.Single());
}

/// <summary>Explicit ES/Daily authoring defaults, qualified against the actual configured capability registry before publication.</summary>
public static class EsDailyExecutionCatalog
{
    public static Guid Id(string value) => StrategyCatalogExamples.StableId("ES.Daily.ThreeStrategies.v1/"+value);
    static TradeSelectionParameterSet Selection(EsDailyStrategyKind kind, int version = 1)
        => EsDailySelectionProfiles.Bind(TradeSelectionDefaultProfiles.Create(Id(EsDailyPolicyIds.ExecutionCode(kind)+"/selection"),TimeFrameType.Daily),
            Id(EsDailyPolicyIds.ExecutionCode(kind)+"/selection"),version,EsDailyPolicyIds.For(kind));
    static TradeSelectionActivation Activation(EsDailyStrategyKind kind,TradeSelectionParameterSet policy, int version = 1)
        => new() { SchemaVersion=2,ParameterSetId=Id(EsDailyPolicyIds.ExecutionCode(kind)+"/activation"),Version=version,InstrumentRoot="ES",TargetHorizon=TimeFrameType.Daily,
            SelectionPolicyReference=new() { Kind=CatalogPipelineParameterKind.TradeSelection,Id=policy.ParameterSetId,Version=policy.Version,PayloadSha256=TradeSelectionPolicy.Hash(policy) },DeploymentKeys=[EsDailyPolicyIds.ExecutionDeployment(kind) with { Version=version }] };
    public static EsDailyWorkflowPolicyReference Workflow(EsDailyStrategyKind kind, EsDailyStopRiskPolicy? stopRiskPolicy = null, int catalogVersion = 1)
    {
        if (stopRiskPolicy is not null || catalogVersion != 1) return Create(kind, 1, stopRiskPolicy: stopRiskPolicy, catalogVersion: catalogVersion).Reference;
        var activation=Activation(kind,Selection(kind));
        return new(activation.ParameterSetId,activation.Version,activation.Hash(),activation.DeploymentKeys.Single());
    }
    public static EsDailyExecutionDraft Create(EsDailyStrategyKind kind, int esProductId, string exchange = "CME", EsDailyStopRiskPolicy? stopRiskPolicy = null, int catalogVersion = 1)
        => Create(kind,esProductId,exchange,stopRiskPolicy,catalogVersion,null);

    public static EsDailyExecutionDraft Create(EsDailyStrategyKind kind, int esProductId, string exchange,
        EsDailyStopRiskPolicy? stopRiskPolicy, int catalogVersion, string? capitalPolicyVersion)
    {
        if (catalogVersion < 1 || catalogVersion > 1 && stopRiskPolicy is null) throw new ArgumentException("Explicit stop-risk policy required for a new execution graph version.");
        if(exchange is not ("CME" or "XCME"))throw new ArgumentException("An ES CME venue is required.",nameof(exchange));
        if(capitalPolicyVersion is not null&&(capitalPolicyVersion!=EsDailyCapitalPolicy.StoneXVersion||
            stopRiskPolicy is null||stopRiskPolicy.RoundTripCommissionUsd!=4.38m||stopRiskPolicy.ExecutionAllowanceTicks!=2))
            throw new ArgumentException("Explicit StoneX funding requires its known policy, round-trip fees and one-tick-per-side execution allowance.",nameof(capitalPolicyVersion));
        var prefix=EsDailyPolicyIds.ExecutionCode(kind);
        CatalogKey Key(StrategyCatalogKind type,string role)=>new(type,Id(prefix+"/"+role),catalogVersion);
        var policy=Selection(kind,catalogVersion);
        var construction=new SelectionConstructionPolicy { SchemaVersion=1,ParameterSetId=Id(prefix+"/construction"),Version=catalogVersion,
            MaximumLegs=1,MinimumDaysToExpiry=catalogVersion>1?1:7,MaximumDaysToExpiry=catalogVersion>1?120:90,MinimumWingWidth=0,MaximumWingWidth=0,DeltaUnits="UnderlyingEquivalent",MaximumDeltaTolerance=.1m };
        var risk=RiskParameterSet.Default(TimeFrameType.Daily) with { ParameterSetId=Id(prefix+"/risk"),MaximumUnits=1 };
        if (stopRiskPolicy is not null)
        {
            stopRiskPolicy.Validate();
            risk = risk with { SchemaVersion = 2, Version = 2, ParameterSetId = Id(prefix + "/risk/ES.Daily.EntryStop.v1"),
                PerTradeRiskFraction = stopRiskPolicy.PerTradeRiskFraction, FuturesLossBasis = EsDailyStopRiskPolicy.Basis,
                FuturesRoundTripCommissionUsd = stopRiskPolicy.RoundTripCommissionUsd,
                FuturesExecutionAllowanceTicks = stopRiskPolicy.ExecutionAllowanceTicks,
                FeePerGrossContract = stopRiskPolicy.RoundTripCommissionUsd / 2 };
            risk.Validate();
        }
        if(capitalPolicyVersion==EsDailyCapitalPolicy.StoneXVersion)
        {
            risk=risk with{ParameterSetId=Id(prefix+"/risk/ES.Daily.EntryStop.v1/"+capitalPolicyVersion),
                MarginPerGrossContract=1450m,FeePerGrossContract=4.38m,VariationReservePerGrossContract=15075m};
            risk.Validate();
        }
        var source=StrategyCatalogExamples.Create();
        var family=source.Single(x=>x.Key.Kind==StrategyCatalogKind.Family) with { Key=Key(StrategyCatalogKind.Family,"family"),Code=prefix+"Family",Name=prefix+" family" };
        var structure=source.Single(x=>x.Code=="Future") with { Key=Key(StrategyCatalogKind.Structure,"structure"),Code=prefix+"Structure",Name=prefix+" outright structure" };
        var variant=source.Single(x=>x.Code==(kind==EsDailyStrategyKind.MorningBull?"LongFuture":"ShortFuture")) with
        { Key=Key(StrategyCatalogKind.Variant,"variant"),Parent=structure.Key,Code=prefix+"Variant",Name=prefix+" variant",
            Settings=JsonSerializer.SerializeToElement(new { TargetNetDelta=kind==EsDailyStrategyKind.MorningBull?1m:-1m,BalanceTolerance=.05m,SymmetricWings=true,MinimumWingWidth=0m,MaximumWingWidth=0m,DeltaUnits="UnderlyingEquivalent" }) };
        var strategy=source.Single(x=>x.Key.Kind==StrategyCatalogKind.Strategy) with { Key=Key(StrategyCatalogKind.Strategy,"strategy"),Code=prefix+"Strategy",Name=EsDailyPolicyIds.For(kind),
            Description="ES/Daily emulator policy with committed DC evidence and full-threshold exits.",Families=[family.Key],Structures=[structure.Key] };
        var rules=CompositionDefaultProfiles.Create([variant],TimeFrameType.Daily,new Black76ComposerPricer().Version);
        rules=rules with { VariantRules=rules.VariantRules.Select(row=>row with { BaseParameters=row.BaseParameters with
        { MinimumDaysToExpiry=catalogVersion>1?1:7,MaximumDaysToExpiry=catalogVersion>1?120:90,LoadingMilliseconds=15000,ExecutionMilliseconds=15000,CandidateLifetimeMilliseconds=30000,MaximumQuoteAgeMilliseconds=5000,
            FeePerContract=stopRiskPolicy is null?row.BaseParameters.FeePerContract:stopRiskPolicy.RoundTripCommissionUsd/2 } }).ToImmutableArray() };
        var schema=new StrategyCatalogDefinition { Key=Key(StrategyCatalogKind.ParameterSchema,"composition-schema"),Code=prefix+"CompositionSchema",Name=prefix+" composition schema",
            Settings=CompositionRulesSchema.Settings(),Capabilities=[new("validator","OrderCompositionRules",1)] };
        var parameters=new StrategyCatalogDefinition { Key=Key(StrategyCatalogKind.ParameterSet,"composition-rules"),Parent=schema.Key,Code=prefix+"CompositionRules",Name=prefix+" composition rules",Settings=JsonSerializer.SerializeToElement(rules) };
        var deployment=new StrategyCatalogDefinition { Key=Key(StrategyCatalogKind.Deployment,"deployment"),Parent=strategy.Key,Code=prefix,Name=EsDailyPolicyIds.For(kind),
            Horizon=TimeFrameType.Daily,Variants=[variant.Key],Products=[new(esProductId,"ES",exchange,"USD")],Capabilities=[new("validator","StructureVariant",1)],
            Parameters=[new("OrderCompositionRules",parameters.Key)],PipelineParameters=[new("selection-policy",CatalogPipelineParameterKind.TradeSelection,policy.ParameterSetId,policy.Version,TradeSelectionPolicy.Hash(policy)),
                new("composition-policy",CatalogPipelineParameterKind.OrderComposition,construction.ParameterSetId,construction.Version,construction.Hash()),
                new("risk-policy",CatalogPipelineParameterKind.RiskManagement,risk.ParameterSetId,risk.Version,risk.Hash())] };
        var activation=Activation(kind,policy,catalogVersion);
        return new(policy,construction,risk,activation,[family,structure,strategy,variant,schema,parameters,deployment]);
    }
}
