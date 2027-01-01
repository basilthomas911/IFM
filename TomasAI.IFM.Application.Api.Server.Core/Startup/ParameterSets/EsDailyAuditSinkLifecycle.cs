using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Starts only the normal composed audit sink; profile-provided sinks keep their own owners.</summary>
public sealed class EsDailyAuditSinkLifecycle(IServiceProvider services):IHostedService
{
    public Task StartAsync(CancellationToken token)=>services.GetRequiredService<IEsDailySnapshotDecisionSink>() is EsDailyBoundedAuditSink owned?owned.StartAsync(token):Task.CompletedTask;
    public Task StopAsync(CancellationToken token)=>services.GetRequiredService<IEsDailySnapshotDecisionSink>() is EsDailyBoundedAuditSink owned?owned.StopAsync(token):Task.CompletedTask;
}
public sealed class EsDailyUnavailableAuditSink(string explanation):IEsDailySnapshotDecisionSink,IEsDailyAuditRecordingDiagnostics
{
    long dropped;
    public long Dropped=>Interlocked.Read(ref dropped);
    public string Diagnostic=>explanation;
    public EsDailyAuditSinkStatus Status=>new(false,0,0,0,0,Dropped,0,0,0,0,0,[new(0,"Unavailable",explanation,null,null)]);
    public ValueTask RecordAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult result,CancellationToken token){Interlocked.Increment(ref dropped);return ValueTask.CompletedTask;}
}
