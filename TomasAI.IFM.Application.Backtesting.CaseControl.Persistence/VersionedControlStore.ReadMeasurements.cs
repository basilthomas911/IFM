using System.Diagnostics;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
public sealed record ControlCurrentReadMeasurements(long Attempts,long FullEnvelopeReads,long Succeeded,long Failed,long TotalElapsedNanoseconds,long MaximumElapsedNanoseconds,string Validation="FreshAuthoritativeHeadAndLease_EveryCall_ExactHeadVerifiedImmutableHeldFilesOnly");
public sealed partial class VersionedControlStore
{
 long currentReadAttempts,currentEnvelopeReads,currentReadSucceeded,currentReadFailed,currentReadElapsed,currentReadMaximum;
 void ObserveCurrentRead(long began,bool successful){var elapsed=checked(Stopwatch.GetElapsedTime(began).Ticks*100);if(successful)Interlocked.Increment(ref currentReadSucceeded);else Interlocked.Increment(ref currentReadFailed);Interlocked.Add(ref currentReadElapsed,elapsed);long prior;do{prior=Interlocked.Read(ref currentReadMaximum);if(prior>=elapsed)break;}while(Interlocked.CompareExchange(ref currentReadMaximum,elapsed,prior)!=prior);}
 public ControlCurrentReadMeasurements CurrentReadMeasurements=>new(Interlocked.Read(ref currentReadAttempts),Interlocked.Read(ref currentEnvelopeReads),Interlocked.Read(ref currentReadSucceeded),Interlocked.Read(ref currentReadFailed),Interlocked.Read(ref currentReadElapsed),Interlocked.Read(ref currentReadMaximum));
}
