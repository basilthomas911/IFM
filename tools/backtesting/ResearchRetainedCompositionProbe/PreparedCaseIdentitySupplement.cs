using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;

namespace Ifm.ResearchRetainedComposition;

/// <summary>Explicit file-only provenance preparation for the selected compiled
/// owner. Original fixture and all source/economic fields remain untouched.</summary>
internal static class PreparedCaseIdentitySupplement
{
 static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 const string MarketKey="ES.Daily.ResolvedMarketCalculationPolicy.v1";
 public static int Run(string[] args)
 {
  if(args.Length!=4)throw new ArgumentException("--bind-code-identity <case.json> <SHA256> <NEW-output-dir>");
  var path=Path.GetFullPath(args[1]);var output=Path.GetFullPath(args[3]);if(Directory.Exists(output)||File.Exists(output))throw new IOException("Fresh supplement directory required");
  byte[] bytes;using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){if(file.Length is <1 or >4194304)throw new InvalidDataException("Bounded prepared case required");bytes=new byte[(int)file.Length];file.ReadExactly(bytes);}
  if(Hash(bytes)!=args[2])throw new InvalidDataException("Original prepared case pin mismatch");
  var original=JsonSerializer.Deserialize<EsDailySnapshotCase>(bytes,Json)??throw new InvalidDataException("Prepared case required");if(original.Snapshots.Length!=4)throw new InvalidDataException("Four original targets required");
  var module=typeof(DailyFuturesGateCalculator).Assembly;var implementation=Hash(File.ReadAllBytes(module.Location));var mvid=module.ManifestModule.ModuleVersionId.ToString("D");var diffs=new List<object>();
  var snapshots=original.Snapshots.Select(s=>
  {
   if(s.SnapshotHash!=EsDailySnapshotWire.Hash(s,Limits))throw new InvalidDataException("Original snapshot hash mismatch");
   var before=(EsDailyCanonicalValue.Map)s.Extensions[MarketKey];
   foreach(var key in new[]{"implementationMvid","implementationSha256"})if(before.Entries.Count(p=>p.Key==key)!=1)throw new InvalidDataException("Original code identity fields required");
   var after=new EsDailyCanonicalValue.Map(before.Entries.Select(p=>p.Key switch{"implementationMvid"=>KeyValuePair.Create<string,EsDailyCanonicalValue>(p.Key,new EsDailyCanonicalValue.String(mvid)),"implementationSha256"=>KeyValuePair.Create<string,EsDailyCanonicalValue>(p.Key,new EsDailyCanonicalValue.String(implementation)),_=>p}).ToImmutableArray());
   var protectionKey=EsDailyProtectionConstructionRecipeCodec.ExtensionKey;var prior=EsDailyProtectionConstructionRecipeCodec.Read(s.Extensions[protectionKey],Limits);
   var protection=EsDailySnapshotProtectionPublication.Create(prior.StrategyCode,prior.PolicyId,prior.ProfileId,prior.ProfilePayloadSha256,prior.ConfigurationSha256,prior.PublishedDrawdownUsd,Limits);
   var next=s with{SnapshotHash=null,Extensions=s.Extensions.SetItem(MarketKey,after).SetItem(protectionKey,protection)};next=next with{SnapshotHash=EsDailySnapshotWire.Hash(next,Limits)};
   var originalBody=s with{SnapshotHash=null,Extensions=s.Extensions.Remove(MarketKey).Remove(protectionKey)};var candidateBody=next with{SnapshotHash=null,Extensions=next.Extensions.Remove(MarketKey).Remove(protectionKey)};
   if(EsDailySnapshotWire.Hash(originalBody,Limits)!=EsDailySnapshotWire.Hash(candidateBody,Limits))throw new InvalidDataException("Identity supplement modified unrelated snapshot data");
   diffs.Add(new{Strategy=s.Identity.StrategyCode,OriginalSnapshotHash=s.SnapshotHash,CandidateSnapshotHash=next.SnapshotHash,MarketBefore=before,MarketAfter=after,ProtectionBefore=s.Extensions[protectionKey],ProtectionAfter=protection,AllOtherSnapshotDataUnchanged=true});return next;
  }).ToImmutableArray();
  var candidate=original with{Snapshots=snapshots,ContentHash=""};candidate=candidate with{ContentHash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(candidate,Json),true),new(128,33554432,100000))};
  Directory.CreateDirectory(output);Write(output,"case.json",candidate);
  var candidatePath=Path.Combine(output,"case.json");Write(output,"identity-supplement.json",new{Contract="PreparedCaseCodeIdentitySupplement.v1",OriginalCase=new{Path=path,Bytes=bytes.Length,Sha256=args[2]},CandidateCase=new{Path=candidatePath,Bytes=new FileInfo(candidatePath).Length,Sha256=Hash(File.ReadAllBytes(candidatePath))},CompiledOwner=new{Path=module.Location,Sha256=implementation,Mvid=mvid},NormalIdentitySource="EsDailySnapshotWorkflowConfiguration (same selected calculator assembly identity)",NormalProtectionFactory="EsDailySnapshotProtectionPublication.Create",Diffs=diffs,OriginalFixtureModified=false,SourceEconomicFinancialDataChanged=false,StrategyDecisionsPerformed=0,OracleRead=false,FinancialActionsPerformed=false});
  Console.WriteLine("Prepared explicit code-identity supplement; original fixture unchanged; workflow evaluations0.");return 0;
 }
 static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
 static void Write<T>(string output,string name,T value){using var file=new FileStream(Path.Combine(output,name),FileMode.CreateNew,FileAccess.Write,FileShare.Read);JsonSerializer.Serialize(file,value,Json);}
}
