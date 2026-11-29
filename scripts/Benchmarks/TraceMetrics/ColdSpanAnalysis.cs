using Microsoft.Diagnostics.Tracing;
using System.Text.Json;

internal static class ColdSpanAnalysis
{
    sealed record Span(long Id, string Stage, string Key, double Start, double End);
    public static void Run(string input, string output)
    {
        var open = new Dictionary<long,(string Stage,string Key,double Start)>();
        var spans = new List<Span>();
        var marks = new List<(string Stage,string Key,double Time)>();
        double start = 0, end = 0;
        var debug = new List<object>(); var counts=new Dictionary<string,int>();
        using (var source = new EventPipeEventSource(input))
        {
            source.Dynamic.All += data =>
            {
                if (data.ProviderName == "IFM-Mailbox-Qualification" && Convert.ToString(data.PayloadByName("name")) == "cold-profile")
                {
                    if (data.ID == (TraceEventID)1) start = data.TimeStampRelativeMSec;
                    if (data.ID == (TraceEventID)2) end = data.TimeStampRelativeMSec;
                }
                if (data.ProviderName != "IFM-Realtime-Cold-Profile") return;
                var eventKey=$"{(int)data.ID}:{data.EventName}"; counts[eventKey]=counts.GetValueOrDefault(eventKey)+1;
                if (debug.Count < 12 || (debug.Count<20 && (int)data.ID!=3)) debug.Add(new {data.EventName,Id=(int)data.ID,Time=data.TimeStampRelativeMSec,Payload=data.PayloadNames.ToDictionary(x=>x,x=>Convert.ToString(data.PayloadByName(x)))});
                if (data.ID == (TraceEventID)1)
                    open[Convert.ToInt64(data.PayloadByName("id"))] = (Convert.ToString(data.PayloadByName("stage"))!,Convert.ToString(data.PayloadByName("key"))!,data.TimeStampRelativeMSec);
                else if (data.ID == (TraceEventID)2)
                {
                    var id = Convert.ToInt64(data.PayloadByName("id"));
                    if (open.Remove(id,out var pending)) spans.Add(new(id,pending.Stage,pending.Key,pending.Start,data.TimeStampRelativeMSec));
                }
                else if (data.ID == (TraceEventID)3)
                {
                    var stage=Convert.ToString(data.PayloadByName("stage"))!; var key=Convert.ToString(data.PayloadByName("key"))!;
                    if(stage.StartsWith("duration/"))
                    {
                        var split=key.LastIndexOf('|'); var duration=double.Parse(key[(split+1)..],System.Globalization.CultureInfo.InvariantCulture);
                        spans.Add(new(spans.Count+1,stage[9..],key[..split],data.TimeStampRelativeMSec-duration,data.TimeStampRelativeMSec));
                    }
                    else marks.Add((stage,key,data.TimeStampRelativeMSec));
                }
            };
            source.Process();
        }
        if(end <= start) throw new InvalidDataException("Missing workload boundary");
        var selected = spans.Where(x=>x.Start>=start && x.End<=end).ToArray();
        object Stats(IEnumerable<double> samples)
        {
            var v=samples.Order().ToArray();
            double P(double q)=>v.Length==0?0:v[(int)Math.Ceiling((v.Length-1)*q)];
            return new {Count=v.Length,SumMs=v.Sum(),P50Ms=P(.5),P95Ms=P(.95),P99Ms=P(.99),MaxMs=P(1)};
        }
        double Union(IEnumerable<Span> sourceSpans)
        {
            double total=0,lastStart=-1,lastEnd=-1;
            foreach(var x in sourceSpans.OrderBy(x=>x.Start))
            {
                var a=Math.Max(start,x.Start);var b=Math.Min(end,x.End);
                if(b<=a)continue;
                if(a>lastEnd){if(lastStart>=0)total+=lastEnd-lastStart;lastStart=a;lastEnd=b;}else lastEnd=Math.Max(lastEnd,b);
            }
            return total+(lastStart>=0?lastEnd-lastStart:0);
        }
        var stages=selected.GroupBy(x=>x.Stage).ToDictionary(g=>g.Key,g=>(object)new {Durations=Stats(g.Select(x=>x.End-x.Start)),WallUnionMs=Union(g),AverageConcurrent=g.Sum(x=>x.End-x.Start)/(end-start)});
        var discovered=marks.Where(x=>x.Stage=="mailbox-discovered").GroupBy(x=>x.Key).ToDictionary(g=>g.Key,g=>g.Min(x=>x.Time));
        var schedules=marks.Where(x=>x.Stage=="schedule-attempt").GroupBy(x=>x.Key).ToDictionary(g=>g.Key,g=>g.Min(x=>x.Time));
        var publication=selected.Where(x=>x.Stage=="destination-publication").GroupBy(x=>x.Key).ToDictionary(g=>g.Key,g=>g.Min(x=>x.Start));
        var deliveries=selected.Where(x=>x.Stage=="delivery-slot").GroupBy(x=>x.Key).ToDictionary(g=>g.Key,g=>g.Min(x=>x.Start));
        var tail=selected.Where(x=>x.Stage=="admit-through-handler").OrderByDescending(x=>x.End).Take(5).Select(x=>new {x.Key,HandlerEndMs=x.End-start,DiscoveredMs=discovered.GetValueOrDefault(x.Key)-start,ScheduleMs=schedules.GetValueOrDefault(x.Key)-start,Stages=selected.Where(s=>s.Key==x.Key).OrderBy(s=>s.Start).Select(s=>new{s.Stage,StartMs=s.Start-start,EndMs=s.End-start,DurationMs=s.End-s.Start}).ToArray()}).ToArray();
        var buckets=Enumerable.Range(0,(int)Math.Ceiling((end-start)/100)).Select(i=>
        {
            var a=start+i*100;var b=Math.Min(end,a+100);
            return new {StartMs=i*100,EndMs=b-start,ConsumerCreatesCompleted=selected.Count(x=>x.Stage=="consumer-create-rpc"&&x.End>=a&&x.End<b),HandlersCompleted=selected.Count(x=>x.Stage=="admit-through-handler"&&x.End>=a&&x.End<b),AckCompleted=selected.Count(x=>x.Stage=="physical-ack"&&x.End>=a&&x.End<b),DiskFlushMs=selected.Where(x=>x.Stage=="disk-flush").Sum(x=>Math.Max(0,Math.Min(b,x.End)-Math.Max(a,x.Start)))};
        }).ToArray();
        File.WriteAllText(output,JsonSerializer.Serialize(new {Input=Path.GetFullPath(input),Debug=debug,EventCounts=counts,RawSpanCount=spans.Count,WorkloadStartMs=start,WorkloadEndMs=end,WallMs=end-start,IncompleteSpans=open.Count,Stages=stages,DiskFiles=selected.Where(x=>x.Stage=="disk-flush").GroupBy(x=>x.Key).ToDictionary(g=>g.Key,g=>Stats(g.Select(x=>x.End-x.Start))),PublicationSlotQueue=Stats(publication.Where(x=>discovered.ContainsKey(x.Key)).Select(x=>x.Value-discovered[x.Key])),DeliverySlotQueue=Stats(deliveries.Where(x=>schedules.ContainsKey(x.Key)).Select(x=>x.Value-schedules[x.Key])),TailMailboxes=tail,Buckets=buckets,Note="Stage sums include overlapping awaits and must not be added as wall time. WallUnion is time when at least one span was open. Queue statistics cover first delivery only. Instrumented diagnostic, not a latency qualification."},new JsonSerializerOptions{WriteIndented=true}));
        File.WriteAllText(Path.ChangeExtension(output,"spans.csv"),"id,stage,key,start_ms,end_ms,duration_ms\n"+string.Join("\n",selected.OrderBy(x=>x.Start).Select(x=>$"{x.Id},{x.Stage},{x.Key},{x.Start-start:F6},{x.End-start:F6},{x.End-x.Start:F6}")));
    }
}
