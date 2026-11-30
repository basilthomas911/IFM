namespace TomasAI.IFM.Research.FuturesItiHmm.Replay;

public sealed record Manifest(string Schema, string Availability, string InputRoot, Session[] Sessions)
{
    public void Validate()
    {
        var roles=new Dictionary<string,int>{{"HmmTraining",0},{"HeadTraining",1},{"Validation",2},{"Test",3}};
        if(Schema!="HMM-C2-Pilot/v1"||Availability!="SimulatedClosePlusOneSecond"||string.IsNullOrWhiteSpace(InputRoot)
            ||Sessions.Length==0||Sessions.Select(s=>s.Date).Distinct().Count()!=Sessions.Length
            ||!Sessions.Select(s=>s.Date).SequenceEqual(Sessions.Select(s=>s.Date).Order())
            ||Sessions.Any(s=>!roles.ContainsKey(s.Role))
            ||!Sessions.Select(s=>roles[s.Role]).SequenceEqual(Sessions.Select(s=>roles[s.Role]).Order())
            ||roles.Keys.Any(r=>!Sessions.Any(s=>s.Role==r)))
            throw new InvalidDataException("Disjoint chronological whole-session HMM/head/validation/test partitions required.");
        var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        foreach(var s in Sessions)
        {
            long Ns(DateOnly date,TimeOnly t)=>checked((TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(t),zone).Ticks-DateTime.UnixEpoch.Ticks)*100);
            if(s.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday||!s.Contract.StartsWith("ES20",StringComparison.Ordinal)
                ||s.Instrument<=0||string.IsNullOrWhiteSpace(s.CalendarEvidence)
                ||s.TickSha256.Length!=64||s.WarmupSha256.Length!=64
                ||s.StartNs!=Ns(s.Date.AddDays(-1),new(18,0))||s.OpenNs!=Ns(s.Date,new(9,30))
                ||s.CutoffNs<=s.OpenNs||s.CutoffNs>s.EndNs||s.EndNs>Ns(s.Date,new(17,0)))
                throw new InvalidDataException("Qualified actual ES identity/calendar and matching local session bounds required.");
        }
        for(int i=1;i<Sessions.Length;i++)if(Sessions[i].StartNs<Sessions[i-1].EndNs)
            throw new InvalidDataException("Overlapping source sessions cannot be partitioned.");
    }
}
public sealed record Session(DateOnly Date,string Role,string Contract,int Instrument,long StartNs,long OpenNs,
    long CutoffNs,long EndNs,string TickSha256,string WarmupSha256,string CalendarEvidence);
