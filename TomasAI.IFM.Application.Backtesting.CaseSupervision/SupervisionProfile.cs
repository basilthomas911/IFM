using System.Security.Cryptography;
using System.Text.Json;
namespace TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed class SupervisionException(string code):InvalidOperationException(code){public string Code{get;}=code;}
public sealed record ChartLimits(int InFlight,int Connections,int PagePoints,int PollMilliseconds,int Charts,int Series,int PointsPerSeries,int TotalPoints,long PlotBytes,long MetadataBytes);
public sealed record SupervisionProfile(string Sha256,string ProfileId,int TotalSeconds,int CleanupReserveSeconds,int FixturePreparationSeconds,int PhaseSeconds,int IoSeconds,int NoProgressSeconds,int CleanupSeconds,int JoinSeconds,int QueueItems,long QueueBytes,int InFlight,long ProcessMemoryBytes,int DatabaseConnections,long DiskBytes,long OriginalRetentionBytes,long TemporaryBytes,long FreeSpaceReserveBytes,int PageItems,long ResponseBytes,int ConsoleLines,ChartLimits Chart,int StartupCausalReceiptLimit=0,int DefaultCausalReceiptLimit=0)
{
 public static SupervisionProfile Read(byte[] pinnedBytes,string expectedSha256)
 {
  if(pinnedBytes.Length is <2 or >1048576||Convert.ToHexStringLower(SHA256.HashData(pinnedBytes))!=expectedSha256)throw new SupervisionException("SUPERVISION.PROFILE_PIN");
  using var doc=JsonDocument.Parse(pinnedBytes);var root=doc.RootElement;Duplicates(root);var limits=root.GetProperty("limits");var c=root.GetProperty("chart");
  long L(JsonElement e,string name){if(!e.TryGetProperty(name,out var v)||!v.TryGetInt64(out var n)||n<=0)throw new SupervisionException("SUPERVISION.POSITIVE_LIMIT:"+name);return n;}
  int I(JsonElement e,string name)=>checked((int)L(e,name));
  int Seconds(JsonElement e,string name){var v=e.GetProperty(name);if(v.GetProperty("unit").GetString()!="Seconds")throw new SupervisionException("SUPERVISION.TIME_UNIT");return I(v,"value");}
  if(root.GetProperty("schemaVersion").GetInt32()!=1)throw new SupervisionException("SUPERVISION.PROFILE_VERSION");
  var profile=new SupervisionProfile(expectedSha256,root.GetProperty("profileId").GetString()??throw new SupervisionException("SUPERVISION.PROFILE_ID"),I(root,"totalAttemptPhysicalSeconds"),I(root,"cleanupReservePhysicalSeconds"),Seconds(root,"fixturePreparationBudget"),Seconds(limits,"phaseTimeout"),Seconds(limits,"ioTimeout"),Seconds(limits,"noProgressTimeout"),Seconds(limits,"cleanupTimeout"),Seconds(limits,"joinTimeout"),I(limits,"queueItems"),L(limits,"queueBytes"),I(limits,"inFlight"),L(limits,"processMemoryBytes"),I(limits,"databasePoolConnections"),L(limits,"diskBytes"),L(limits,"originalRetentionBytes"),L(limits,"temporaryBytes"),L(limits,"freeSpaceReserveBytes"),I(limits,"pageItems"),L(limits,"responseBytes"),I(limits,"consoleLines"),new(I(c,"inFlight"),I(c,"databaseConnections"),I(c,"pagePoints"),I(c,"pollPhysicalMilliseconds"),I(c,"maximumCharts"),I(c,"maximumSeries"),I(c,"pointsPerSeries"),I(c,"totalPoints"),L(c,"plotBytes"),L(c,"metadataBytes")),I(limits,"startupCausalReceiptLimit"),I(limits,"defaultCausalReceiptLimit"));
  profile.Validate();return profile;
 }
 public void Validate()
 {
  var numbers=new long[]{TotalSeconds,CleanupReserveSeconds,FixturePreparationSeconds,PhaseSeconds,IoSeconds,NoProgressSeconds,CleanupSeconds,JoinSeconds,QueueItems,QueueBytes,InFlight,ProcessMemoryBytes,DatabaseConnections,DiskBytes,OriginalRetentionBytes,TemporaryBytes,FreeSpaceReserveBytes,PageItems,ResponseBytes,ConsoleLines,Chart.InFlight,Chart.Connections,Chart.PagePoints,Chart.PollMilliseconds,Chart.Charts,Chart.Series,Chart.PointsPerSeries,Chart.TotalPoints,Chart.PlotBytes,Chart.MetadataBytes,StartupCausalReceiptLimit,DefaultCausalReceiptLimit};
  if(numbers.Any(n=>n<=0)||TotalSeconds>86400||CleanupReserveSeconds>=TotalSeconds||CleanupSeconds+JoinSeconds>CleanupReserveSeconds||PhaseSeconds>TotalSeconds-CleanupReserveSeconds||IoSeconds>TotalSeconds-CleanupReserveSeconds||NoProgressSeconds>TotalSeconds-CleanupReserveSeconds||Chart.InFlight!=1||Chart.Connections>2||Chart.PagePoints>2048||Chart.PollMilliseconds<1000||Chart.Charts>16||Chart.Series>64||Chart.PointsPerSeries>16384||Chart.TotalPoints>65536||Chart.PlotBytes>2097152||Chart.MetadataBytes>262144)throw new SupervisionException("SUPERVISION.UNSUPPORTED_PROFILE");
  if(ProfileId.Length is <1 or >256||Sha256.Length!=64||!Sha256.All(char.IsAsciiHexDigitLower))throw new SupervisionException("SUPERVISION.PROFILE_IDENTITY");
 }
 static void Duplicates(JsonElement e){if(e.ValueKind==JsonValueKind.Object){var names=new HashSet<string>(StringComparer.Ordinal);foreach(var p in e.EnumerateObject()){if(!names.Add(p.Name))throw new SupervisionException("SUPERVISION.DUPLICATE_PROPERTY");Duplicates(p.Value);}}else if(e.ValueKind==JsonValueKind.Array)foreach(var x in e.EnumerateArray())Duplicates(x);}
}
