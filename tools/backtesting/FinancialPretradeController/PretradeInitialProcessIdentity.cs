using System.ComponentModel;
using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeController;
public static class PretradeInitialProcessIdentity
{
 public static async Task<WorkerProcessIdentity> ObserveAsync(int originalPid,long originalStart,WorkerPinnedFile image,Func<WorkerProcessIdentity> inspect,Func<bool> exited,Action requireOriginalStart,CancellationToken token)
 {var began=Stopwatch.GetTimestamp();while(true){token.ThrowIfCancellationRequested();requireOriginalStart();if(exited())throw new InvalidDataException("PRETRADE.CHILD_EXIT_BEFORE_IMAGE_OBSERVED");try{var actual=inspect();if(actual.ProcessId!=originalPid||actual.ProcessStartedUtcTicks!=originalStart||!Path.GetFullPath(actual.ExecutablePath).Equals(Path.GetFullPath(image.Path),StringComparison.OrdinalIgnoreCase)||actual.ExecutableSha256!=image.Sha256)throw new InvalidDataException("PRETRADE.CHILD_IMAGE_OR_KERNEL_IDENTITY_CHANGED");requireOriginalStart();return actual;}catch(InvalidDataException e)when(e.Message=="WORKER.V2.PROCESS_IMAGE_MISSING"){}catch(Win32Exception e)when(e.NativeErrorCode==299){}if(Stopwatch.GetElapsedTime(began)>TimeSpan.FromSeconds(5))throw new TimeoutException("PRETRADE.ORIGINAL_CHILD_IMAGE_OBSERVATION_TIMEOUT");await Task.Delay(25,token);}}
}
