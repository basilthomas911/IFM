using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Research.FuturesItiHmm.Replay;

namespace TomasAI.IFM.Research.FuturesItiHmm.HmmYear;

public sealed record HmmYearManifest(string Schema,string InputRoot,Session[] Sessions,Dictionary<string,string>? SourceFacades=null)
{
    public void Validate()
    {
        if(Schema!="HmmYear/v1"||string.IsNullOrWhiteSpace(InputRoot)||Sessions.Length==0||Sessions.Select(s=>s.Date).Distinct().Count()!=Sessions.Length
            ||!Sessions.Select(s=>s.Date).SequenceEqual(Sessions.Select(s=>s.Date).Order()))throw new InvalidDataException("Frozen ordered HMM year manifest required.");
        foreach(var s in Sessions)
        {
            var role=s.Date<=new DateOnly(2026,4,30)?"HmmTraining":s.Date<=new DateOnly(2026,6,30)?"HeadTraining":s.Date<=new DateOnly(2026,8,31)?"Tune":"Validation";
            if(s.Role!=role||s.Date<new DateOnly(2025,11,3)||s.Date>new DateOnly(2026,10,30)||s.StartNs>=s.OpenNs||s.OpenNs>=s.CutoffNs||s.CutoffNs>s.EndNs
                ||s.CalendarEvidence.Length==0||s.TickSha256.Length!=64||s.WarmupSha256.Length!=64)throw new InvalidDataException("Role chronology or source qualification mismatch.");
        }
        if(new[]{"HmmTraining","HeadTraining","Tune","Validation"}.Any(role=>!Sessions.Any(s=>s.Role==role)))throw new InvalidDataException("All four disjoint roles required.");
    }
}
public sealed record NativeObservation(string Id,string Session,string Segment,long AtNs,int CanonicalEvent,int Direction,double[] Raw,bool[] Mask,int Context)
{
    public HmmObservation Observation()=>new(CanonicalEvent,Context,Raw,Mask);
}
public sealed record NativeDay(string Schema,DateOnly Date,string Role,string TickHash,string WarmupHash,long SourceRows,
    int InitializationSeeds,NativeObservation[] Events,ReplayWave[] Waves);
public sealed record SeedArtifact(string Schema,ulong Seed,string ManifestHash,string[] TrainingDates,string[] EventHashes,long ObservationCount,
    double[] Means,double[] Scales,HmmTrainingOptions Options,HmmTrainingAttempt Attempt,ParameterData? Parameters,string Runtime);
public sealed record HmmArtifact(string Schema,ulong SelectedSeed,string ManifestHash,string[] TrainingDates,string[] EventHashes,
    long ObservationCount,double[] Means,double[] Scales,ParameterData Parameters,double[] Occupancy,string Runtime,string SelectionRule);

public static class Io
{
    public static readonly JsonSerializerOptions Json=new(){WriteIndented=false,NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals};
    public static T Read<T>(string path)=>JsonSerializer.Deserialize<T>(File.ReadAllBytes(path),Json)??throw new InvalidDataException($"Missing {path}");
    public static void Write(string path,object value)=>File.WriteAllText(path,JsonSerializer.Serialize(value,Json));
    public static HmmYearManifest Manifest(string path){var m=Read<HmmYearManifest>(path);m.Validate();return m;}
    public static void NewOutput(string output)
    {
        var resolved=Path.GetFullPath(output);var allowed=Path.GetFullPath(".test-results")+Path.DirectorySeparatorChar;
        if(!resolved.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||Directory.Exists(output)||File.Exists(output))throw new InvalidOperationException("New isolated research output required.");Directory.CreateDirectory(output);
    }
    public static string Folder(HmmYearManifest m,Session s)=>m.SourceFacades?.GetValueOrDefault(s.Date.ToString("yyyy-MM-dd"))??Path.Combine(m.InputRoot,s.Date.ToString("yyyy-MM-dd"));
    public static void CheckSource(HmmYearManifest m,Session s)
    {
        var f=Folder(m,s);if(MarketReplay.Hash(Path.Combine(f,"trades-all.csv"))!=s.TickSha256||MarketReplay.Hash(Path.Combine(f,"warmup-bars.csv"))!=s.WarmupSha256)throw new InvalidDataException("Frozen input hash differs.");
    }
    public static ReplayResult Replay(HmmYearManifest m,Session s,Action<ReplayFrame>? observer=null)=>MarketReplay.Run(Folder(m,s),s.Date,s.Contract,s.Instrument,s.StartNs,s.OpenNs,s.CutoffNs,s.EndNs,observer);
    public static Dictionary<DateOnly,NativeDay> EventDays(HmmYearManifest m,string eventRoot,string[] roles)
    {
        var result=new Dictionary<DateOnly,NativeDay>();
        foreach(var path in Directory.EnumerateFiles(eventRoot,"events-*.json",SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var date=DateOnly.ParseExact(Path.GetFileNameWithoutExtension(path)[7..],"yyyy-MM-dd",CultureInfo.InvariantCulture);var s=m.Sessions.Single(s=>s.Date==date);
            if(!roles.Contains(s.Role))continue; // no opening/deserializing head/tuning/validation observations during HMM fitting
            var day=Read<NativeDay>(path);if(day.Schema!="HmmYearEvents/v1"||day.Date!=date||day.Role!=s.Role||day.TickHash!=s.TickSha256||day.WarmupHash!=s.WarmupSha256||!result.TryAdd(date,day))throw new InvalidDataException("Native event identity/role mismatch.");
            if(day.Events.Select(e=>e.Segment).Distinct().Count()!=1||day.Events.Any(e=>e.Session!=date.ToString("yyyy-MM-dd")||e.Segment!=date.ToString("yyyy-MM-dd")))throw new InvalidDataException("Unexpected segment/session boundary; cannot connect independent segments.");
            if(day.Events.Length==0||day.Events.Any(e=>e.Raw.Length!=7||e.Mask.Length!=7||e.CanonicalEvent is <0 or >5||e.Context is <0 or >4))throw new InvalidDataException("Nonempty K3/D7 native stream required.");
        }
        if(result.Count!=m.Sessions.Count(s=>roles.Contains(s.Role)))throw new InvalidDataException("Incomplete native event prefix.");return result;
    }
    public static IReadOnlyList<IReadOnlyList<HmmObservation>> Segments(HmmYearManifest m,Dictionary<DateOnly,NativeDay> days,string role)
        =>m.Sessions.Where(s=>s.Role==role).Select(s=>(IReadOnlyList<HmmObservation>)days[s.Date].Events.Select(e=>e.Observation()).ToArray()).ToArray();
    public static string[] EventHashes(string eventRoot,IEnumerable<DateOnly> dates)
    {
        var selected=dates.ToHashSet();return Directory.EnumerateFiles(eventRoot,"events-*.json",SearchOption.AllDirectories)
            .Where(p=>selected.Contains(DateOnly.ParseExact(Path.GetFileNameWithoutExtension(p)[7..],"yyyy-MM-dd",CultureInfo.InvariantCulture)))
            .Order(StringComparer.Ordinal).Select(p=>$"{Path.GetFileName(p)}|{MarketReplay.Hash(p)}").ToArray();
    }
}
