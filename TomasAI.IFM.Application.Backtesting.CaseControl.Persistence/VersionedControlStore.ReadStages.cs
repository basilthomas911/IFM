using System.Diagnostics;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
public enum ControlReadStage{MutationGateAcquire,MutationPathValidation,MutationFileOpen,HeadPathValidation,HeadFileOpen,HeadBytesRead,HeadStrictParse,OwnerValidation}
public sealed record ControlReadStageMeasurement(ControlReadStage Stage,long Calls,long TotalElapsedNanoseconds,long MaximumElapsedNanoseconds);
public sealed partial class VersionedControlStore
{
 readonly long[] readStageCalls=new long[8],readStageElapsed=new long[8],readStageMaximum=new long[8];
 public ControlReadStageMeasurement[] ReadStageMeasurements=>Enum.GetValues<ControlReadStage>().Select(s=>new ControlReadStageMeasurement(s,Interlocked.Read(ref readStageCalls[(int)s]),Interlocked.Read(ref readStageElapsed[(int)s]),Interlocked.Read(ref readStageMaximum[(int)s]))).ToArray();
 ReadStageScope MeasureReadStage(ControlReadStage stage)=>new(this,stage,Stopwatch.GetTimestamp());
 readonly struct ReadStageScope(VersionedControlStore owner,ControlReadStage stage,long started):IDisposable
 {
  public void Dispose(){var index=(int)stage;var elapsed=checked(Stopwatch.GetElapsedTime(started).Ticks*100);Interlocked.Increment(ref owner.readStageCalls[index]);Interlocked.Add(ref owner.readStageElapsed[index],elapsed);long prior;do{prior=Interlocked.Read(ref owner.readStageMaximum[index]);if(prior>=elapsed)break;}while(Interlocked.CompareExchange(ref owner.readStageMaximum[index],elapsed,prior)!=prior);}
 }
}
