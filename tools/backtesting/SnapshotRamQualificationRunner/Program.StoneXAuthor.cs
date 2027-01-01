using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotRamQualificationAuthoring;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

namespace Ifm.SnapshotRamQualificationRunner;
public static partial class Program
{
 static int AuthorStoneX(string[] args)
 {
  var reentry=args[0]=="--author-stonex-reentry";
  var configurationBytes=File.ReadAllBytes(args[5]);
  if(Convert.ToHexStringLower(SHA256.HashData(configurationBytes))!=args[6])throw new InvalidDataException("Pinned authoring configuration changed.");
  var configuration=JsonSerializer.Deserialize<Dictionary<string,string?>>(configurationBytes,Json)!;
  var setup=RamSetupAuthor.Build(args[1],args[2],args[3],args[4],configuration,args[7],args[8]);
  var payload=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(File.ReadAllBytes(args[2]),Json)!;
  var sourceConfiguration=Path.Combine(Path.GetDirectoryName(args[2])!,"configuration.json");
  var saved=JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(File.ReadAllBytes(sourceConfiguration),Json)!;
  static EsDailyNumber D(decimal value)=>new(EsDailyNumericType.Decimal,"points","SyntheticControlled.StoneXAutomatic.v1",ExactText:value.ToString(System.Globalization.CultureInfo.InvariantCulture));
  static EsDailyField<EsDailyNumber> F(double value)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Float64,"points","SyntheticControlled.StoneXAutomatic.v1",BitsHex:BitConverter.DoubleToInt64Bits(value).ToString("x16")));
  static EsDailyField<EsDailyNumber> N(long value)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","SyntheticControlled.StoneXAutomatic.v1",ExactText:value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
  var declaration=reentry?
   "SyntheticControlled.StoneXReentry.v1: bear prefix 6000,6015.25,6000; source5992.5; adverse6010.5; subsequent6028 with6028/6028.25book; new wave6043.25,6028,6020.5 with6020.75/6021book; subsequent6004.75 with6004.75/6005book. No financial facts or expected outcomes are supplied to the workflow.":
   "SyntheticControlled.StoneXAutomatic.v1: bear prefix 6000,6015.25,6000; entry5992.5; adverse6010.5 warning then reduction; new downward DC5995.5 then5980 native extension. No financial facts are authored.";
  var provenance=new BacktestingPreparedProvenance("StoneX.AutomaticMonitoring.Controlled",Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(declaration))),"SyntheticControlled.StoneXAutomatic.v1",true,"Authored event+1000ns receive/available, ordered source; not historical data.");
  var start=payload.Calendar.SessionOpenNs;var instrument=payload.ReplayRecords[0].InstrumentId;var publisher=payload.ReplayRecords[0].PublisherId;
  var records=new List<BacktestingPreparedReplayRecord>();
  void Add(decimal price,bool book,long elapsedNs,decimal? bid=null)
  {
   var ordinal=records.Count+1;var ns=start+elapsedNs;var b=bid??price-.25m;
   var row=new BacktestingPreparedReplayRecord(ordinal,ordinal,ns,ns+1000,ns+1000,instrument,book?BacktestingPreparedReplayKind.Book:BacktestingPreparedReplayKind.Trade,
    book?null:D(price),book?null:1,[new(D(b),100)],[new(D(b+.25m),100)],provenance,ordinal,null,publisher);
   row=row with{OriginalRowSha256=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(row,Json)))};records.Add(row);
  }
  Add(6000,false,0);Add(6015.25m,false,1_000_000_000);Add(6000,false,2_000_000_000);
  Add(5992.5m,false,3_000_000_000);Add(5993,true,3_020_000_000,5992.75m);
  Add(5992.5m,false,4_000_000_000);Add(6010.5m,false,5_000_000_000);Add(6010.5m,false,6_000_000_000);
  Add(6010.5m,true,6_020_000_000,6010.25m);
  if(reentry){
   Add(6028m,false,7_000_000_000);Add(6028.25m,true,7_020_000_000,6028m);Add(6028m,false,8_000_000_000);
   Add(6043.25m,false,9_000_000_000);Add(6028m,false,10_000_000_000);Add(6020.5m,false,11_000_000_000);
   Add(6021m,true,11_020_000_000,6020.75m);Add(6020.5m,false,12_000_000_000);
   Add(6004.75m,false,13_000_000_000);Add(6005m,true,13_020_000_000,6004.75m);Add(6004.75m,false,14_000_000_000);
  }else{
   Add(5995.5m,false,7_000_000_000);Add(5980,false,8_000_000_000);Add(5980.25m,true,8_020_000_000,5980m);Add(5980,false,9_000_000_000);
  }
  var feed=records.Where(r=>r.Kind==BacktestingPreparedReplayKind.Trade&&r.Ordinal>3).Select(r=>new BacktestingPreparedFeedPublication(r.Ordinal,r.EventNs,r.AvailableNs,r.Ordinal,true,"controlled-generation")).ToImmutableArray();
  var cohort=payload.InitialSeed.DcIndicators!.Value! with{Atr14=F(15),Ema20=F(5980),Ema50=F(5990),Ema200=F(6000)};
  var flattenNs=start+(long)TimeSpan.FromHours(6.25).Ticks*100;
  // The inherited one-entry fixture binds its publication only through open+8s.
  // A genuine later wave needs an explicitly configured binding covering this case;
  // retain the published policy identity, source ages and candidate lifetimes.
  if(reentry)payload=payload with{StrategyTemplates=payload.StrategyTemplates.Select(t=>t with{
   Configuration=t.Configuration with{Value=t.Configuration.Value! with{EffectiveEndNs=N(flattenNs)}}}).ToImmutableArray()};
  payload=payload with{ReplayRecords=records.ToImmutableArray(),InitialSeed=payload.InitialSeed with{DcIndicators=EsDailyField<EsDailyIndicatorFacts>.Present(cohort),PrefixLastOrdinal=3},
   StrategyTemplates=payload.StrategyTemplates.Select(t=>t.Strategy!="MorningBear"?t:t with{PolicyDeclarations=t.PolicyDeclarations! with{ProtectionConstruction=EsDailyProtectionConstructionRecipeCodec.Seal(t.PolicyDeclarations!.ProtectionConstruction! with{Schema=EsDailyProtectionConstructionRecipeCodec.SelectedVersion,PublishedDrawdownUsd=1750m,ExitPolicyVersion=EsDailyExitPolicyVersions.MorningBear1750,ContentHash=""},EsDailyProtectionConstructionRecipeCodec.Limits)}}).ToImmutableArray(),
   Calendar=payload.Calendar with{FlattenNs=N(flattenNs)},FeedPublications=feed,FeedPublicationsSha256=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(feed,Json)))};
  // These are explicit cold code-owned policy inputs for the newly compiled candidate,
  // not publication/financial receipts. The normal financial graph still republishes its own policies.
  var code=typeof(EsDailySnapshotMarketPolicy).Assembly;var codeSha=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(code.Location)));
  EsDailyCanonicalValue BindCode(EsDailyCanonicalValue? value)=>value is EsDailyCanonicalValue.Map map?new EsDailyCanonicalValue.Map(map.Entries.Select(pair=>new KeyValuePair<string,EsDailyCanonicalValue>(pair.Key,
   pair.Key=="implementationMvid"?new EsDailyCanonicalValue.String(code.ManifestModule.ModuleVersionId.ToString("D")):pair.Key=="implementationSha256"?new EsDailyCanonicalValue.String(codeSha):pair.Value)).ToImmutableArray()):throw new InvalidDataException("Explicit code-owned calculation input required.");
  payload=payload with{StrategyTemplates=payload.StrategyTemplates.Select(t=>t with{PolicyDeclarations=t.PolicyDeclarations! with{
   MarketCalculation=BindCode(t.PolicyDeclarations!.MarketCalculation),ProtectionConstruction=EsDailyProtectionConstructionRecipeCodec.Seal(t.PolicyDeclarations.ProtectionConstruction! with{ImplementationMvid=code.ManifestModule.ModuleVersionId,ImplementationSha256=codeSha,ContentHash=""},EsDailyProtectionConstructionRecipeCodec.Limits)}}).ToImmutableArray()};
  var stop=new EsDailyStopRiskPolicy(1,1m,4.38m,2);
  var deployment=setup.Deployment with{StopRiskPolicy=stop,Request=setup.Deployment.Request with{
   Portfolio=setup.Deployment.Request.Portfolio with{MaximumContracts=15,ContractCapitalPolicyVersion=EsDailyCapitalPolicy.StoneXVersion},
   Strategies=setup.Deployment.Request.Strategies.Select(s=>s with{Workflow=EsDailyExecutionCatalog.Workflow(s.Kind,stop,s.Workflow!.Deployment.Version)}).ToArray(),
   Activation=setup.Deployment.Request.Activation with{FlattenUtc=DateTime.UnixEpoch.AddTicks(flattenNs/100)}}};
  var fundingBytes=File.ReadAllBytes(Path.Combine(args[3],"tools/backtesting/recipes/es-daily/funding/v1/stonex-cap15-buffered.candidate.json"));
  var funding=EsDailyFundingRecipeContract.Bind(fundingBytes,Convert.ToHexStringLower(SHA256.HashData(fundingBytes)),"IsolatedCandidate/StoneX.Cap15.Buffered/v1",new(128,4194304,100000));
  setup=setup with{Deployment=deployment,Funding=funding,FinancialSettings=setup.FinancialSettings with{InitialCapitalUsd=250000m,CommissionPerContractSideUsd=2.19m,IntradayFuturesMarginPerContractUsd=1450m,SlippageTicks=1,CapitalPolicyVersion=EsDailyCapitalPolicy.StoneXVersion},
   FinancialRecipe=setup.FinancialRecipe with{CapitalPolicyVersion=EsDailyCapitalPolicy.StoneXVersion,Limits=new(0,100000,250000,250000,10000000,250000,15,1)}};
  var boundedConfiguration=new Dictionary<string,string?>(setup.ConfigurationTemplates,StringComparer.OrdinalIgnoreCase){
   ["AppSettings:EsDailySnapshot:MaximumBytes"]="1048576",
   ["AppSettings:EsDailySnapshot:Audit:MaximumBytes"]=reentry?"805306368":"402653184",
   ["AppSettings:EsDailySnapshot:Audit:ShutdownTimeoutMilliseconds"]="60000"};
  setup=setup with{ConfigurationTemplates=boundedConfiguration};
  setup.Validate();_ = TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentCommands.Hash(setup.Deployment);
  var root=Path.GetDirectoryName(Path.GetFullPath(args[9]))!;Directory.CreateDirectory(root);
  void Save(string path,object value){if(File.Exists(path))throw new InvalidOperationException("Authored evidence already exists.");File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(value,Json));}
  var payloadPath=Path.Combine(root,"prepared-stonex-session.json");Save(payloadPath,payload);var hash=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(payloadPath)));
  saved=saved with{SelectedStrategies=["MorningBear"],Sessions=[new(payload.SessionDate,hash,["MorningBear"])]};
  Save(Path.Combine(root,"configuration.json"),saved);Save(args[9],setup);Save(Path.Combine(root,"source-declaration.json"),new{declaration,Classification="SyntheticControlled",FinancialFactsAuthored=false,Rows=records.Count,SameGrantReentry=reentry,MaximumAuditGroups=reentry?16:8});
  Console.WriteLine("Authored isolated StoneX automatic-monitoring inputs.");return 0;
 }
}



