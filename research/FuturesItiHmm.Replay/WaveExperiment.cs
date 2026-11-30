using System.Text.Json;
using System.Text.Json.Serialization;

namespace TomasAI.IFM.Research.FuturesItiHmm.Replay;

public sealed record InspectionEntry(DateOnly Date,string Exposure,string Evidence,string[] PriorUses);
public sealed record DevelopmentFold(string Id,DateOnly[] Hmm,DateOnly[] Head,DateOnly[] Validation);
public sealed record WaveExperiment(string Schema,string DesignHash,string SpecificationHash,string PlanHash,
    string InputRoot,Session[] Development,DevelopmentFold[] Folds,DateOnly[] FinalHmm,DateOnly[] FinalHead,
    Session[] Test,InspectionEntry[] Registry,string FreshStatus,string DateSelectionPolicy)
{
    public void Validate()
    {
        if(Schema!=WaveProtocol.Schema||new[]{DesignHash,SpecificationHash,PlanHash}.Any(h=>h.Length!=64||!h.All(Uri.IsHexDigit))
            ||string.IsNullOrWhiteSpace(InputRoot)||string.IsNullOrWhiteSpace(DateSelectionPolicy)||Folds.Length<3)
            throw new InvalidDataException("Version-2 experiment/provenance required.");
        if(Development.Select(s=>s.Date).Distinct().Count()!=Development.Length||Test.Select(s=>s.Date).Distinct().Count()!=Test.Length
            ||Registry.Select(s=>s.Date).Distinct().Count()!=Registry.Length||Folds.Select(f=>f.Id).Distinct().Count()!=Folds.Length)
            throw new InvalidDataException("Duplicate date/fold/inspection identity.");
        var all=Development.Select(s=>s.Date).ToHashSet();var validated=new HashSet<DateOnly>();
        foreach(var f in Folds)
        {
            if(f.Validation.Length==0)throw new InvalidDataException("A required validation fold cannot be empty.");
            Chronology(f.Hmm,f.Head,f.Validation);
            if(f.Hmm.Concat(f.Head).Concat(f.Validation).Any(d=>!all.Contains(d))||f.Validation.Any(d=>!validated.Add(d)))
                throw new InvalidDataException("Unknown development date or overlapping validation blocks.");
        }
        Chronology(FinalHmm,FinalHead,[]);
        if(FinalHmm.Concat(FinalHead).Any(d=>!all.Contains(d)))throw new InvalidDataException("Unknown final fit date.");
        if(Test.Length==0)
        {
            if(FreshStatus!="UnseenDataUnavailable")throw new InvalidDataException("Missing test must be an explicit blocker.");
        }
        else
        {
            if(FreshStatus!="FrozenUninspected"||Test.Any(s=>all.Contains(s.Date)||s.Date<=Development.Max(x=>x.Date)))
                throw new InvalidDataException("Fresh test must follow development without overlap.");
            foreach(var s in Test)
            {
                var entry=Registry.SingleOrDefault(r=>r.Date==s.Date);
                if(entry is null||entry.Exposure!="Uninspected"||string.IsNullOrWhiteSpace(entry.Evidence))
                    throw new InvalidDataException("UnseenDataUnavailable: inspection evidence cannot certify this period as fresh.");
            }
        }
        // Reuse the qualified source/calendar validation without changing the legacy manifest.
        foreach(var s in Development.Concat(Test))
        {
            var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
            long Ns(DateOnly d,TimeOnly t)=>checked((TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(t),zone).Ticks-DateTime.UnixEpoch.Ticks)*100);
            if(!s.Contract.StartsWith("ES20",StringComparison.Ordinal)||s.Instrument<=0||s.StartNs>=s.OpenNs||s.OpenNs>=s.CutoffNs
                ||s.CutoffNs>s.EndNs||s.CalendarEvidence.Length==0||s.TickSha256.Length!=64||s.WarmupSha256.Length!=64
                ||s.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday||s.StartNs!=Ns(s.Date.AddDays(-1),new(18,0))
                ||s.OpenNs!=Ns(s.Date,new(9,30))||s.EndNs>Ns(s.Date,new(17,0)))
                throw new InvalidDataException("Unqualified session.");
        }
        if(!Development.Select(s=>s.Date).SequenceEqual(Development.Select(s=>s.Date).Order())
            ||!Test.Select(s=>s.Date).SequenceEqual(Test.Select(s=>s.Date).Order()))throw new InvalidDataException("Sessions must be ordered.");
    }
    static void Chronology(DateOnly[] hmm,DateOnly[] head,DateOnly[] validation)
    {
        if(hmm.Length==0||head.Length==0||hmm.Max()>=head.Min()||validation.Length>0&&head.Max()>=validation.Min()
            ||hmm.Concat(head).Concat(validation).Distinct().Count()!=hmm.Length+head.Length+validation.Length
            ||new[]{hmm,head,validation}.Any(a=>!a.SequenceEqual(a.Order())))
            throw new InvalidDataException("Whole-session forward chronology/label-availability violated.");
    }
    public static readonly JsonSerializerOptions Json=new(){WriteIndented=true,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true,
        NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals};
}

public sealed record FamilyArtifact(HeadFamily Family,string[] Columns,FeatureTransform Transform,HeadFit Fit);
public sealed record WaveArtifact(string Schema,string ExperimentHash,string DesignHash,string SpecificationHash,
    ParameterData Hmm,double[] Means,double[] Scales,double[] Occupancy,ulong SelectedSeed,string Runtime,HeadFamily Winner,FamilyArtifact[] Champions,
    string[] SourceHashes,string SnapshotClock,string Weighting,string RealClock)
{
    public void Validate()
    {
        if(Schema!=WaveProtocol.Schema||SnapshotClock!=WaveProtocol.SnapshotClock||Weighting!=WaveProtocol.Weighting||RealClock!=WaveProtocol.RealClock
            ||ExperimentHash.Length!=64||DesignHash.Length!=64||SpecificationHash.Length!=64||Means.Length!=7||Scales.Length!=7
            ||Means.Any(x=>!double.IsFinite(x))||Scales.Any(x=>!double.IsFinite(x)||x<1e-6)||Occupancy.Length!=3
            ||Occupancy.Any(x=>!double.IsFinite(x)||x<=0)||Math.Abs(Occupancy.Sum()-1)>1e-12||Champions.Length==0
            ||SelectedSeed is not(11 or 29 or 47)||string.IsNullOrWhiteSpace(Runtime)||SourceHashes.Length==0
            ||Champions.Select(c=>c.Family).Distinct().Count()!=Champions.Length||Champions.All(c=>c.Family!=Winner))
            throw new InvalidDataException("Invalid version-2 artifact/provenance.");
        var p=Hmm.Model();if(p.StateCount!=3||p.ContinuousDimension!=7)throw new InvalidDataException("Market HMM schema mismatch.");
        foreach(var c in Champions)
        {
            var n=WaveProtocol.Dimension(c.Family);
            if(c.Columns.Length!=n||c.Fit.Coefficients.Length!=n||!c.Fit.Converged
                ||!c.Transform.Columns.SequenceEqual(WaveProtocol.Continuous(c.Family))
                ||c.Family is HeadFamily.GOnly or HeadFamily.GDirect or HeadFamily.GHMM or HeadFamily.GNoMemory&&c.Fit.Coefficients[0]<0)
                throw new InvalidDataException("Head schema/convergence/constraint mismatch.");
            OutcomeHead.Logit(c.Fit,c.Transform.Apply(new double[n]));
        }
    }
    public void Save(string path){Validate();File.WriteAllText(path,JsonSerializer.Serialize(this,WaveExperiment.Json));}
    public static WaveArtifact Load(string path){var a=JsonSerializer.Deserialize<WaveArtifact>(File.ReadAllBytes(path),WaveExperiment.Json)
        ??throw new InvalidDataException("Missing artifact.");a.Validate();return a;}
    public HmmParameters NoMemory()
    {
        var p=Hmm;return new(Occupancy,Enumerable.Range(0,3).Select(_=>(double[])Occupancy.Clone()).ToArray(),p.Events,p.Contexts,p.Means,p.Variances);
    }
}
