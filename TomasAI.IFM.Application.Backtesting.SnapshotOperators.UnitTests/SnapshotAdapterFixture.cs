using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
internal static partial class SnapshotAdapterFixture
{
 internal const long At=1793802780000000000;
 internal static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 internal static EsDailyField<T> P<T>(T v)where T:class=>EsDailyField<T>.Present(v);
 internal static EsDailyField<EsDailyNumber> N(long v,string unit="nanoseconds")=>P(new EsDailyNumber(EsDailyNumericType.Int64,unit,"SyntheticControlled.AdapterUnit",ExactText:v.ToString(CultureInfo.InvariantCulture)));
 internal static EsDailyField<EsDailyNumber> D(decimal v,string unit="points")=>P(new EsDailyNumber(EsDailyNumericType.Decimal,unit,"SyntheticControlled.AdapterUnit",ExactText:v.ToString(CultureInfo.InvariantCulture)));
 internal static EsDailyField<EsDailyNumber> F(double v)=>P(new EsDailyNumber(EsDailyNumericType.Float64,"points","SyntheticControlled.AdapterUnit",BitsHex:BitConverter.DoubleToUInt64Bits(v).ToString("x16")));
 internal static EsDailyField<EsDailyPolicyScalars> Scalars(params (string Name,EsDailyField<EsDailyNumber> Value)[] values)=>P(new EsDailyPolicyScalars{Items=values.Select(x=>new EsDailyPolicyScalar(x.Name,x.Value)).ToImmutableArray()});
 internal static EsDailySourceReceipt Receipt()=>new(){SourceEpoch=P("controlled-generation"),SourceOrdinal=N(1407,"sequence"),EventNs=N(At),ObservedNs=N(At),AvailableNs=N(At),SourceVersion=P("ControlledCalendar.v1")};
 internal static decimal Price(EsDailyStrategyCode code)=>code==EsDailyStrategyCode.MorningBull?6002.5m:code==EsDailyStrategyCode.MorningBear?5992.5m:code==EsDailyStrategyCode.AfternoonBullFade?6010.25m:5985m;
 internal static EsDailyStrategySnapshot Input(EsDailyStrategyCode code=EsDailyStrategyCode.MorningBull)
 {
  using var doc=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures/morning-bull-profit.opening-group.json")));
  var s=JsonSerializer.Deserialize<EsDailyStrategySnapshot>(doc.RootElement.GetProperty("snapshots")[(int)code],EsDailySnapshotJson.CreateOptions())!;
  var bull=code is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;
  var instrument=s.InstrumentSession.Value! with{TickSize=D(.25m),Multiplier=D(50m,"USD/point"),Currency=P("USD"),FlattenNs=N(At+3_600_000_000_000),IsTradingSession=P(new EsDailyFlag(true)),Windows=P(new EsDailyWindowRoster{Items=[new(){WindowId=P(code.ToString()),StartNs=N(At-1_000_000_000),EndNs=N(At+3_600_000_000_000)}]})};
  var declaration=new EsDailyCanonicalValue.Map(new Dictionary<string,EsDailyCanonicalValue>{{"provenanceKind",new EsDailyCanonicalValue.String("CodeOwned")},{"policyId",new EsDailyCanonicalValue.String("DailyFuturesGate.v3")},{"implementationMvid",new EsDailyCanonicalValue.String(typeof(DailyFuturesGateCalculator).Assembly.ManifestModule.ModuleVersionId.ToString("D"))},{"sourceMethod",new EsDailyCanonicalValue.String("TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor.IntrinsicTimeStrategyWorkflowRealtimeActor.CreateAssessmentExecute")},{"implementationSha256",new EsDailyCanonicalValue.String(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(typeof(DailyFuturesGateCalculator).Assembly.Location))))}}.ToImmutableArray());
  s=s with{Configuration=P(Configuration(s.Configuration.Value!,code)),Market=P(Market(Price(code))),InstrumentSession=P(instrument) with{SourceReceipt=Receipt()},ObservationCut=P(s.ObservationCut.Value! with{SignalCreatedNs=N(At),OriginalCreatedOnNs=N(At),KnowledgeCutNs=N(At)}),Catalog=P(s.Catalog.Value! with{EsPermitted=P(new EsDailyFlag(true)),FuturesPermitted=P(new EsDailyFlag(true)),CapabilitySha256=P(new string('2',64)),CapabilityVersion=P("1"),MaximumQuantity=N(1,"contracts"),PermittedWaveRegime=P(bull?"Up":"Down"),PermittedOrderBias=P(code==EsDailyStrategyCode.MorningBull?"Bullish":"Bearish")}),Extensions=s.Extensions.SetItem("ES.Daily.ResolvedMarketCalculationPolicy.v1",declaration),SnapshotHash=null};
  var config=s.Configuration.Value!;var recipe=EsDailyProtectionConstructionRecipeCodec.Seal(new(EsDailyProtectionConstructionRecipeCodec.Version,code,config.PolicyId.Value!,config.ConstructionPolicy.Value!,new string('c',64),config.ContentSha256.Value!,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(typeof(EsDailySnapshotCompositionPolicy).Assembly.Location))),typeof(EsDailySnapshotCompositionPolicy).Assembly.ManifestModule.ModuleVersionId,code==EsDailyStrategyCode.MorningBear?2000m:null,""),Limits);
  s=s with{Extensions=s.Extensions.SetItem(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,EsDailyProtectionConstructionRecipeCodec.Write(recipe))};
  s=Native(s,code);return s with{SnapshotHash=EsDailySnapshotWire.Hash(s,Limits)};
 }
}
