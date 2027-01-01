using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
using static SnapshotAdapterFixture;
namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

/// <summary>Explicit synthetic source and prepared-policy inputs. No physical publication/recovery receipt is invented.</summary>
internal static class StoneXQuantityLifecycleInputs
{
 internal static readonly EsDailyCanonicalLimits Bound=new(128,1048576,100000);
 internal static RiskParameterSet Policy()=>new(){SchemaVersion=2,Version=2,ParameterSetId=Guid.NewGuid(),TargetHorizon=TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily,
  MaximumUnits=1,PerTradeRiskFraction=1m,MarginPerGrossContract=1450m,FeePerGrossContract=4.38m,VariationReservePerGrossContract=15075m,
  FuturesLossBasis=EsDailyStopRiskPolicy.Basis,FuturesRoundTripCommissionUsd=4.38m,FuturesExecutionAllowanceTicks=2};
 internal static EsDailyPublishedPortfolioRiskPolicy[] Prepare(StoneXFinancialTestContext c,DateTime until)=>Enum.GetValues<EsDailyExecutionPolicy>().Select(strategy=>{
  var p=Policy();var key=EsDailyPolicyIds.ExecutionDeployment(Enum.Parse<EsDailyStrategyKind>(strategy.ToString()));var d=c.Book.Funds[0].Deployments.Single(x=>x.Reference.DeploymentKey==key);
  var limits=c.Book.Funds[0].Limits.Concat(d.Limits).DistinctBy(x=>(x.ScopeKind,x.ScopeKey,x.Measure,x.Unit)).ToImmutableArray();
  var a=new RiskSizingAuthority(c.Book.PortfolioId,c.Book.Funds[0].FundId,key,FinancialScopeKeys.Underlying("ES","CME","USD"),c.Grant.InitialAccountCash,c.Grant.InitialAccountCash,100000,limits,[],c.Clock.GetUtcNow().UtcDateTime,until,"Emulator");
  // Positive source metadata is controlled input to the prepared evaluator. This test does not claim a Reference publication proof.
  return new EsDailyPublishedPortfolioRiskPolicy(strategy,1,p.Serialize(),p.Hash(),a,d.Reference);
 }).ToArray();
 internal static async Task<EsDailySnapshotRiskInputEnvelope> CreateAsync(StoneXFinancialTestContext c,EsDailyPublishedPortfolioRiskPolicy[] policies,
  Guid runId,Guid epoch,int wave,decimal available,DateTime until,CancellationToken token)
 {
  var now=c.Clock.GetUtcNow().UtcDateTime;var ns=(now.Ticks-DateTime.UnixEpoch.Ticks)*100;var offset=ns-At;var original=Guid.NewGuid();var group=EsDailyCanonicalIdentity.GroupId("StoneXSyntheticFinancial",runId.ToString("D"),original,Bound);
  var fundingBytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures/stonex-cap15-buffered.candidate.json"));
  var funding=EsDailyFundingRecipeContract.Bind(fundingBytes,Convert.ToHexStringLower(SHA256.HashData(fundingBytes)),"IsolatedCandidate/StoneX.Cap15.Buffered/v1",Bound);
  var snapshots=Enum.GetValues<EsDailyStrategyCode>().Select(code=>{
   var raw=Input(code);var node=JsonSerializer.SerializeToNode(raw,EsDailySnapshotJson.CreateOptions())!;
   void Shift(JsonNode? n){if(n is JsonObject o){if(o["numericType"]?.GetValue<string>()=="Int64"&&o["exactText"] is{} number&&long.TryParse(number.GetValue<string>(),out var value)){
      var unit=o["unit"]?.GetValue<string>();if(unit=="nanoseconds"&&value>1000000000000000)o["exactText"]=(value+offset).ToString(CultureInfo.InvariantCulture);
      else if(unit is "recordOrdinal" or "sequence")o["exactText"]=(value+wave*10000L).ToString(CultureInfo.InvariantCulture);}
     foreach(var pair in o.ToArray())Shift(pair.Value);
    }else if(n is JsonArray a)foreach(var child in a)Shift(child);}
   Shift(node);var json=node.ToJsonString().Replace("ES20261218",c.Grant.ExactContract,StringComparison.Ordinal).Replace("2026-11-04",DateOnly.FromDateTime(now).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),StringComparison.Ordinal).Replace("controlled-generation",epoch.ToString(),StringComparison.Ordinal).Replace("controlled-epoch-1",epoch.ToString(),StringComparison.Ordinal);
   var s=JsonSerializer.Deserialize<EsDailyStrategySnapshot>(json,EsDailySnapshotJson.CreateOptions())!;
   s=s with{Identity=s.Identity with{Namespace="StoneXSyntheticFinancial",EvaluationScopeId=runId.ToString("D"),OriginalTriggerId=original,GroupId=group,EvaluationId=EsDailyCanonicalIdentity.EvaluationId("StoneXSyntheticFinancial",runId.ToString("D"),original,code.ToString(),Bound),SnapshotId=EsDailyCanonicalIdentity.SnapshotId("StoneXSyntheticFinancial",runId.ToString("D"),original,code.ToString(),Bound)}};
   var p=RiskParameterSet.Read(policies.Single(x=>x.Strategy.ToString()==code.ToString()).PayloadJson);var selected=policies.Single(x=>x.Strategy.ToString()==code.ToString());var cfg=s.Configuration.Value!;
   cfg=cfg with{Enabled=P(new EsDailyFlag(code==EsDailyStrategyCode.MorningBear)),RiskPolicy=P(p.Hash()),RiskLimit=D(1,"fraction"),MinimumMarginPerContract=D(1450,"USD"),RequiredCapitalPerContract=D(16529.38m,"USD"),FundingPolicy=P(EsDailyFundingRecipeContract.StoneXPolicyId),
    CostSettings=Scalars(("FeePerContract",D(2.19m,"USD")),("SlippageTicksPerLeg",D(1,"ticks")))};
   var instrument=s.InstrumentSession.Value! with{IsShortened=P(new EsDailyFlag(false)),FlattenNs=N((until.Ticks-DateTime.UnixEpoch.Ticks)*100),ValueDate=P(DateOnly.FromDateTime(now).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture))};
   var barEnd=ns/EsDailyCompletedCohortPolicy.IntervalNs*EsDailyCompletedCohortPolicy.IntervalNs;var indicators=s.Market.Value!.CurrentIndicators.Value!;
   indicators=indicators with{BarEndNs=N(barEnd),PublishedNs=N(barEnd-500_000_000),AvailableNs=N(barEnd+500_000_000),AtrReceipt=P(indicators.AtrReceipt.Value! with{CalculatedNs=N(barEnd-500_000_000)})};
   s=s with{Configuration=P(cfg),InstrumentSession=P(instrument) with{SourceReceipt=s.InstrumentSession.SourceReceipt},Catalog=P(s.Catalog.Value! with{DeploymentId=P(TradeSelectionContracts.KeyText(selected.Authority.DeploymentKey))}),
    Market=P(s.Market.Value! with{BidSize=D(100,"contracts"),AskSize=D(100,"contracts"),CurrentIndicators=P(indicators)}),PriorContext=P(new EsDailyPriorContext{KnownConsumed=P(new EsDailyFlag(false))})};
   var authority=selected.SizingAuthority with{AvailableCash=available,RiskCapital=available,EvaluatedAtUtc=now,ValidUntilUtc=until};
   var captured=new EsDailyCapturedRiskAuthority(s.Identity.Namespace,s.Identity.EvaluationScopeId,c.Grant.ExactContract,c.Grant.AccountAlias,"StoneXSynthetic.PreparedPolicy.v1","SyntheticControlled",true,new(){SourceId=P("ControlledFinancialInput"),SourceVersion=P("1"),AvailableNs=N(ns)},authority);
   var policyNode=new EsDailyCanonicalValue.Map(new Dictionary<string,EsDailyCanonicalValue>{{"payloadJson",new EsDailyCanonicalValue.String(p.Serialize())},{"payloadSha256",new EsDailyCanonicalValue.String(p.Hash())},{"environment",new EsDailyCanonicalValue.String("Emulator")}}.ToImmutableArray());
   s=s with{Extensions=s.Extensions.SetItem("ES.Daily.ResolvedRiskPolicy.v1",policyNode).SetItem(EsDailyFundingRecipeContract.ExtensionKey,EsDailyFundingRecipeContract.Metadata(funding)).SetItem(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,EsDailyCapturedRiskAuthorityCodec.Write(captured))
    .SetItem("ES.Daily.ResolvedPortfolioParameters.v1",new EsDailyCanonicalValue.Map(new Dictionary<string,EsDailyCanonicalValue>{{"portfolioId",new EsDailyCanonicalValue.Integer(c.Book.PortfolioId.ToString(CultureInfo.InvariantCulture))},{"fundId",new EsDailyCanonicalValue.Integer(c.Grant.FundId.ToString(CultureInfo.InvariantCulture))},{"accountAlias",new EsDailyCanonicalValue.String(c.Grant.AccountAlias)}}.ToImmutableArray()))
    .SetItem("ES.Daily.ResolvedProduct.v1",new EsDailyCanonicalValue.Map(new Dictionary<string,EsDailyCanonicalValue>{{"symbol",new EsDailyCanonicalValue.String("ES")},{"exchange",new EsDailyCanonicalValue.String("CME")},{"currency",new EsDailyCanonicalValue.String("USD")}}.ToImmutableArray()))};
   if(code==EsDailyStrategyCode.MorningBear){var mb=s.MorningBear.Value!;var w=mb.Wave.Value!;var receipt=new EsDailySourceReceipt{SourceId=P("SyntheticControlled.NativePrefix"),SourceVersion=P("1"),SourceEpoch=P(epoch.ToString()),SourceOrdinal=N(1407+wave*10000,"sequence"),KnownThroughOrdinal=N(1407+wave*10000,"sequence"),KnownThroughNs=N(ns),EventNs=N(ns),AvailableNs=N(ns)};
    w=w with{FirstExtension=new(){Status=EsDailyFieldStatus.NotObserved,KnownThroughWatermark=receipt},Replacement=new(){Status=EsDailyFieldStatus.NotObserved,KnownThroughWatermark=receipt}};
    s=s with{MorningBear=P(mb with{Wave=P(w),SignalIndicators=P(new EsDailyIndicatorFacts{Atr14=F(15),Warm=P(new EsDailyFlag(true)),Valid=P(new EsDailyFlag(true))}),Protection=P(mb.Protection.Value! with{TrailDistance=D(35),DrawdownAmount=D(1750,"USD")})}),DcIndicators=P(s.DcIndicators.Value! with{Ema20=F(5980),Ema50=F(5990),Ema200=F(6000),Warm=P(new EsDailyFlag(true)),Valid=P(new EsDailyFlag(true))})};
    var recipe=new EsDailyProtectionConstructionRecipe(EsDailyProtectionConstructionRecipeCodec.SelectedVersion,code,cfg.PolicyId.Value!,cfg.ConstructionPolicy.Value!,new string('c',64),cfg.ContentSha256.Value!,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(typeof(EsDailySnapshotCompositionPolicy).Assembly.Location))),typeof(EsDailySnapshotCompositionPolicy).Assembly.ManifestModule.ModuleVersionId,1750m,""){ExitPolicyVersion=EsDailyExitPolicyVersions.MorningBear1750};
    recipe=EsDailyProtectionConstructionRecipeCodec.Seal(recipe,EsDailyProtectionConstructionRecipeCodec.Limits);s=s with{Extensions=s.Extensions.SetItem(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,EsDailyProtectionConstructionRecipeCodec.Write(recipe))};
   }
   s=s with{SnapshotHash=null};return s with{SnapshotHash=EsDailySnapshotWire.Hash(s,Bound)};
  }).ToArray();
  var sink=new Sink();using var coordinator=new EsDailySnapshotSelectionCoordinator(TimeProvider.System,_=>DateTimeOffset.UtcNow.AddSeconds(15),Bound,8,32);
  var workflow=new EsDailySnapshotWorkflow(sink,()=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()*1000000,Bound,"PhysicalDiagnostic",new EsDailySnapshotMarketPolicy(),coordinator,new EsDailySnapshotCompositionPolicy(),new EsDailySnapshotRiskPolicy(Bound));
  var zero=new EsDailyNumber(EsDailyNumericType.Int64,"nanoseconds","SyntheticControlled",ExactText:ns.ToString(CultureInfo.InvariantCulture));var one=zero with{ExactText="1",Unit="ratio"};
  var mapping=new EsDailyClockMapping("StoneXSyntheticFinancial","1","SyntheticControlled","ScenarioUtc","PhysicalDiagnostic",zero,zero,one,one);
  await Task.WhenAll(snapshots.Select(s=>workflow.EvaluateAsync(new(new("EvaluateEsDailyStrategySnapshotCommand"),s,s.PriorContext.Value!,mapping,Guid.NewGuid().ToString()),token).AsTask()));
  var target=snapshots.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBear);var results=sink.Results.Where(r=>r.Identity==target.Identity).OrderBy(r=>r.Operator).ToImmutableArray();
  var bad=results.Where(r=>r.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||r.BusinessDecision is not(EsDailyBusinessDecision.Eligible or EsDailyBusinessDecision.Selected or EsDailyBusinessDecision.Composed or EsDailyBusinessDecision.RiskApproved)).ToArray();
  Assert.True(bad.Length==0,string.Join("; ",results.Select(r=>$"{r.Operator}:{r.ReasonCode}:{r.Explanation}")));
  var frame=new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyMonitoringFrame(epoch,c.Grant.ExactContract,DateOnly.FromDateTime(now),wave,ns,5992.5m,100);
  var session=new EsDailySessionEntityId(runId,DateOnly.FromDateTime(now),c.Grant.ExactContract,"StoneXSyntheticFinancial");
  var observation=new EsDailyRamObservation(new(EsDailyRamSourceKind.PreparedHistorical,runId,epoch,session),wave,frame,ns){CalculationSourceOrdinal=1407+wave*10000};
  var envelope=new EsDailySnapshotRiskInputEnvelope(EsDailySnapshotRiskInputCodec.Version,Guid.NewGuid(),target.Identity.EvaluationId,target,results){Protection=new(target.Identity.EvaluationId,target.SnapshotHash!,"ScenarioUtc",null,64,4096,c.Grant.GrantId,c.Grant.OwnerGeneration){Schema="EsDailySnapshotProtectionProof.Ram.v2",RamSignal=observation}};
  EsDailySnapshotRiskInputCodec.Validate(envelope);return envelope;
 }
 sealed class Sink:IEsDailySnapshotDecisionSink{internal readonly ConcurrentQueue<EsDailyOperatorResult> Results=new();public ValueTask RecordAsync(EsDailyStrategySnapshot s,EsDailyOperatorResult r,CancellationToken t){Results.Enqueue(r);return ValueTask.CompletedTask;}}
}





