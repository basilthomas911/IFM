using System.Diagnostics;
using System.ComponentModel;
using Ifm.SnapshotNormalQualification;
public class SamplerDiagnosticTests
{
 [Fact]public void Current_actual_process_kernel_identity_is_authenticated(){using var p=Process.GetCurrentProcess();var live=NativeJournalProcessSampler.ReadLiveObserved(p.Id,"FocusedActualControllerProcess");Assert.NotNull(live);Assert.Equal(p.StartTime.ToUniversalTime().Ticks,live.Value.Started);Assert.Equal(Path.GetFullPath(p.MainModule!.FileName),live.Value.Image);}
 [Fact]public void Protected_kernel_process_denial_preserves_exact_pid_scope_and_win32(){var error=Assert.Throws<InvalidDataException>(()=>NativeJournalProcessSampler.ReadLiveObserved(4,"FocusedProtectedKernelProcess"));Assert.Contains("pid=4",error.Message);Assert.Contains("scope=FocusedProtectedKernelProcess",error.Message);var original=Assert.IsType<Win32Exception>(error.InnerException);Assert.Contains("win32="+original.NativeErrorCode,error.Message);Assert.Equal(5,original.NativeErrorCode);}
}
