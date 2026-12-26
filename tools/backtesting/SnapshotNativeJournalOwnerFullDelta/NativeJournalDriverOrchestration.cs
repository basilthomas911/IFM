using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
namespace Ifm.SnapshotNativeJournalOwner;
public sealed record NativeJournalPartialProgress(string Stage,int ActualMappedAcknowledgments,int ActualJournalAcknowledgments,int ActualOriginalCommands,string? PendingOriginalRawFields,DateTimeOffset? LastActualNativeClockUtc,int PendingApplicationWork,SupervisionSnapshot Supervision){public TomasAI.IFM.Application.Backtesting.Replay.ReplayStageTimingSnapshot? NativeDriverTimings{get;init;}public TomasAI.IFM.Application.Backtesting.Replay.ReplayStageTimingSnapshot? WriterTimings{get;init;}public TomasAI.IFM.Application.Backtesting.Replay.ReplayStageTimingSnapshot? OriginalReadTimings{get;init;}}
/// <summary>Many individually bounded I/O operations form one owned orchestration, not one I/O.</summary>
public static class NativeJournalDriverOrchestration
{
 public static async Task<T> RunAsync<T>(AttemptSupervisor original,Func<CancellationToken,Task<T>> operation,Action<Task> retain,CancellationToken caller)
 {
  original.RequireAdmission();using var linked=CancellationTokenSource.CreateLinkedTokenSource(caller,original.AdmissionToken);
  var physical=operation(linked.Token);retain(physical);original.TrackEstablishedEffect(physical);
  try{return await physical.WaitAsync(linked.Token).ConfigureAwait(false);}
  catch when(physical.IsFaulted){return await physical.ConfigureAwait(false);}
 }
}
/// <summary>Only a genuine underlying ACK can advance the original owner's progress witness.</summary>
public sealed class NativeJournalProgressEpoch(IReplayMarketEpoch actual,AttemptSupervisor original):IReplayMarketEpoch
{
 public Guid Generation=>actual.Generation;
 public void Register(uint i,ushort p,string c,long t,bool v)=>actual.Register(i,p,c,t,v);
 public void RegisterSource(uint source,ReadOnlySpan<uint> instruments)=>actual.RegisterSource(source,instruments);
 public void CompleteWarmup(uint instrument)=>actual.CompleteWarmup(instrument);
 public void AdvanceClock(DateTimeOffset at)=>actual.AdvanceClock(at);
 public ReplayPublications Apply(ReplayMarketFrame input){original.RequireAdmission();return actual.Apply(input);}
 public void Acknowledge(ulong sequence){original.RequireAdmission();actual.Acknowledge(sequence);original.ObserveProgress("ActualNativeJournalAck",checked((long)sequence));}
 public void StopAdmission()=>actual.StopAdmission();public void Dispose()=>actual.Dispose();
}
