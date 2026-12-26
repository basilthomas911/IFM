using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
if(args.Length!=2||File.Exists(args[1]))throw new ArgumentException("<independent derivation> <new receipt>");
using var input=JsonDocument.Parse(File.ReadAllBytes(args[0]));var rows=new List<object>();var guards=new List<string>();
decimal D(string s)=>decimal.Parse(s,CultureInfo.InvariantCulture);
foreach(var row in input.RootElement.GetProperty("Derivations").EnumerateArray()){
 var file=row.GetProperty("casePin");var bytes=File.ReadAllBytes(file.GetProperty("Path").GetString()!);
 if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=file.GetProperty("Sha256").GetString())throw new InvalidDataException("ORACLE.CASE.PIN");
 var model=JsonSerializer.Deserialize<EsDailySnapshotCase>(bytes,EsDailySnapshotJson.CreateOptions())!;
 var s=model.Snapshots.Single(s=>s.Identity.GroupId==row.GetProperty("groupId").GetString()&&s.Identity.StrategyCode.ToString()==row.GetProperty("target").GetString());
 decimal Scalar(string key)=>D(s.Configuration.Value!.PricingSettings.Value!.Items.Single(x=>x.Name==key).Value.Value!.ExactText!);
 var bid=D(s.Market.Value!.Bid.Value!.ExactText!);var ask=D(s.Market.Value.Ask.Value!.ExactText!);var tick=D(s.InstrumentSession.Value!.TickSize.Value!.ExactText!);
 var direction=s.Catalog.Value!.PermittedOrderBias.Value=="Bullish"?1:-1;var calls=new List<decimal>();
 var actual=CompositionSignedDebitMath.Calculate(direction>0?ask:-bid,direction>0?bid:-ask,Scalar("MidpointToNaturalFraction"),Scalar("MaximumAdverseMoveTicks"),p=>{calls.Add(p);return tick;});
 var expected=row.GetProperty("calculation");
 if(actual.Raw!=D(expected.GetProperty("rawSignedDebit").GetString()!)||actual.Midpoint!=D(expected.GetProperty("midpoint").GetString()!)||actual.Limit!=D(expected.GetProperty("secondFloor").GetString()!)||direction*actual.Limit!=D(expected.GetProperty("brokerLimit").GetString()!)||calls.Count!=2||calls[0]!=actual.Raw||calls[1]!=D(expected.GetProperty("firstFloor").GetString()!))throw new InvalidDataException("ORACLE.BASELINE_ARITHMETIC_MISMATCH");
 rows.Add(new{Alias=row.GetProperty("caseAlias").GetString(),Direction=direction,actual.Natural,actual.Best,actual.Midpoint,actual.Raw,actual.Limit,BrokerLimit=direction*actual.Limit,TickCallbackPrices=calls});
}
void Check(bool value,string name){if(!value)throw new InvalidDataException(name);guards.Add(name);}
Check(EsDailyCompositionRoundingPolicy.FloorTwice(-5992.3125m,_=>.25m)==-5992.50m,"negative_floor_not_truncation");
Check(EsDailyCompositionRoundingPolicy.FloorTwice(6002.4375m,_=>.25m)==6002.25m,"positive_floor_preserved");
Check(EsDailyCompositionRoundingPolicy.FloorTwice(-5992.50m,_=>.25m)==-5992.50m,"negative_exact_grid_unchanged");
Check(EsDailyCompositionRoundingPolicy.FloorTwice(1.28m,p=>p>=1.26m?.25m:.10m)==1.20m,"second_tick_uses_first_limit");
Check(EsDailyCompositionRoundingPolicy.FloorTwice(-1.28m,p=>p<=-1.29m?.25m:.10m)==-1.50m,"negative_second_tick_tier_preserved");
try{_=EsDailyCompositionRoundingPolicy.FloorTwice(1m,_=>0m);throw new InvalidDataException("zero tick accepted");}catch(ArgumentOutOfRangeException){guards.Add("invalid_tick_rejected");}
var owner=typeof(CompositionSignedDebitMath).Assembly;
File.WriteAllText(args[1],JsonSerializer.Serialize(new{Schema="IFM.SP10.IndependentPricingBaselineParity.v1",Cases=rows,Guards=guards,Passed=rows.Count+guards.Count,ExpectedSource=Path.GetFullPath(args[0]),ExpectedSourceSha256=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(args[0]))),DomainSha256=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(owner.Location))),Scope="Pure baseline arithmetic AFTER independent rational/Decimal expectations were authored. No evaluator, actual runtime records, actors, broker, DB or infrastructure."},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine($"PASS {rows.Count} independent prices + {guards.Count} guards");
