using System.Diagnostics;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Three bounded existing intake activities; physical observations only, never replay authority.</summary>
public sealed class ReplayIntakeTimings : IDisposable
{
    readonly ActivityListener listener;
    readonly object gate=new();
    readonly Dictionary<string,(long Count,double Total,double Maximum)> rows=[];
    bool stopped;
    static bool Selected(string name)=>name is "esdaily.native.position_routes" or "esdaily.native.resolve_owner" or "esdaily.native.forward";
    public ReplayIntakeTimings()
    {
        listener=new() {
            ShouldListenTo=source=>source.Name=="TomasAI.IFM.EsDaily.Intake",
            Sample=(ref ActivityCreationOptions<ActivityContext> options)=>Selected(options.Name)?ActivitySamplingResult.AllData:ActivitySamplingResult.None,
            ActivityStopped=activity=>
            {
                lock(gate)
                {
                    if(stopped || !Selected(activity.OperationName))return;
                    var prior=rows.GetValueOrDefault(activity.OperationName);
                    var elapsed=activity.Duration.TotalMilliseconds;
                    rows[activity.OperationName]=(prior.Count+1,prior.Total+elapsed,Math.Max(prior.Maximum,elapsed));
                }
            }
        };
        ActivitySource.AddActivityListener(listener);
    }
    public object StopAndSnapshot()
    {
        Dispose();
        lock(gate)return new {Version=1,PhysicalDiagnosticsOnly=true,OverlappingTimesAreNotAdditive=true,
            Measurements=rows.OrderBy(x=>x.Key).Select(x=>new {Name=x.Key,x.Value.Count,TotalMilliseconds=x.Value.Total,MaximumMilliseconds=x.Value.Maximum}).ToArray()};
    }
    public void Dispose(){lock(gate)stopped=true;listener.Dispose();}
}
