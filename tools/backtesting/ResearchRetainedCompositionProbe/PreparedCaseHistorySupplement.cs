using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.ResearchRetainedComposition;

/// <summary>Explicit opt-in to the existing SyntheticControlled five-session test
/// recipe; never infers authentic production-history qualification or a winner.</summary>
internal static class PreparedCaseHistorySupplement
{
 const string Recipe="SyntheticControlled.MorningBull.H2Qualified5.v1";
 const string RecipeSourceSha="31a357f44ac479d3e0eb9e2c3aa00cbf7db8d8e51bdce0c3a48638a5c4466d9a";
 static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 public static int Run(string[] args)
 {
  if(args.Length!=4)throw new ArgumentException("--bind-controlled-h2-qualified5 <case.json> <SHA256> <NEW-output-dir>");
  var path=Path.GetFullPath(args[1]);var output=Path.GetFullPath(args[3]);if(Directory.Exists(output)||File.Exists(output))throw new IOException("Fresh controlled-data supplement directory required");
  byte[] bytes;using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){if(file.Length is <1 or >4194304)throw new InvalidDataException("Bounded prepared case required");bytes=new byte[(int)file.Length];file.ReadExactly(bytes);}if(Hash(bytes)!=args[2])throw new InvalidDataException("Exact input pin required");
  var original=JsonSerializer.Deserialize<EsDailySnapshotCase>(bytes,Json)??throw new InvalidDataException("Prepared case required");
  if(original.CaseId!="SP12.MorningBull.Profit.ApplicationLifecycle.v2"||original.Provenance.Classification.Value!="SyntheticControlled"||original.Snapshots.Length!=4)throw new InvalidDataException("Explicit original MorningBull SyntheticControlled fixture required");
  var s=original.Snapshots.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);var h=s.MorningBull.Value!.History.Value!;
  if(s.SnapshotHash!=EsDailySnapshotWire.Hash(s,Limits)||h.Qualified is not null||h.PriorSessions is not null)throw new InvalidDataException("Original missing qualification fields required; no overwrite of authored history");
  var expected=h.ExpectedSessions.Value!.Items;var actual=h.EligibleSessions.Value!.Items;var date=DateOnly.Parse(s.InstrumentSession.Value!.ValueDate.Value!,CultureInfo.InvariantCulture);
  if(expected.Length!=5||actual.Length!=5||actual.Select(x=>x.SessionId.Value).Distinct().Count()!=5||expected.Any(e=>!actual.Any(a=>a.SessionId.Value==e.SessionId.Value))||actual.Any(a=>a.Eligible.Value?.Value!=true||a.Complete.Value?.Value!=true||DateOnly.Parse(a.ValueDate.Value!,CultureInfo.InvariantCulture)>=date))throw new InvalidDataException("Existing five complete prior eligible controlled sessions required");
  long Integer(EsDailyField<EsDailyNumber> n)=>n.Status==EsDailyFieldStatus.Present?long.Parse(n.Value!.ExactText!,CultureInfo.InvariantCulture):throw new InvalidDataException("Explicit controlled history counts required");
  if(Integer(h.ResolvedWaves)!=5||Integer(h.FailedWaves)!=2||actual.Sum(a=>Integer(a.ResolvedWaves))!=5||actual.Sum(a=>Integer(a.FailedWaves))!=2)throw new InvalidDataException("Pinned controlled recipe wave counts do not match");
  var supplemented=h with{Qualified=EsDailyField<EsDailyFlag>.Present(new(true)),PriorSessions=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"sessions",Recipe,ExactText:"5"))};
  var next=s with{SnapshotHash=null,MorningBull=s.MorningBull with{Value=s.MorningBull.Value! with{History=s.MorningBull.Value.History with{Value=supplemented}}}};next=next with{SnapshotHash=EsDailySnapshotWire.Hash(next,Limits)};
  var candidate=original with{ContentHash="",Snapshots=original.Snapshots.Select(x=>x.Identity==s.Identity?next:x).ToImmutableArray()};candidate=candidate with{ContentHash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(candidate,Json),true),new(128,33554432,100000))};
  Directory.CreateDirectory(output);Write(output,"case.json",candidate);var target=Path.Combine(output,"case.json");
  Write(output,"controlled-history-supplement.json",new{Contract="PreparedControlledHistorySupplement.v1",Recipe,RecipeSource="tools/backtesting/ResearchPressureOutcome.UnitTests/PressureOutcomeTests.cs:Snapshots",RecipeSourceSha256=RecipeSourceSha,Classification="SyntheticControlled.NotAuthenticProductionHistory",OriginalCase=new{Path=path,Sha256=args[2]},CandidateCase=new{Path=target,Sha256=Hash(File.ReadAllBytes(target))},Target=s.Identity.StrategyCode,OriginalSnapshotHash=s.SnapshotHash,CandidateSnapshotHash=next.SnapshotHash,QualifiedBefore=h.Qualified,QualifiedAfter=supplemented.Qualified,PriorSessionsBefore=h.PriorSessions,PriorSessionsAfter=supplemented.PriorSessions,ExistingSessionCount=5,ResolvedWaves=5,FailedWaves=2,AllOtherDataUnchanged=true,StrategyEvaluations=0,OracleRead=false,FinancialActionsPerformed=false});
  Console.WriteLine("Prepared explicit controlled H2 recipe; five original sessions retained; workflow evaluations0.");return 0;
 }
 static string Hash(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
 static void Write<T>(string output,string name,T value){using var f=new FileStream(Path.Combine(output,name),FileMode.CreateNew,FileAccess.Write,FileShare.Read);JsonSerializer.Serialize(f,value,Json);}
}
