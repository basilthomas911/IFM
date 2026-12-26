using System.Diagnostics;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
public sealed class FinancialNativeLifetimeIdentityTests
{
 [Fact]public void Same_actual_retained_process_metadata_is_accepted_without_starting_an_exit_wait()
 {using var process=Process.GetCurrentProcess();var actual=StackProcessIdentity.Capture(process);FinancialNativeEstablishedLifetime.RequireIdentity(actual,actual,actual.ExecutablePath);}
 [Theory][InlineData("pid")][InlineData("start")][InlineData("observedPath")][InlineData("selectedPath")]
 public void Pid_reuse_and_unselected_image_reject_before_lifetime_registration(string fault)
 {
  using var process=Process.GetCurrentProcess();var expected=StackProcessIdentity.Capture(process);var observed=expected;var selected=expected.ExecutablePath;
  if(fault=="pid")observed=observed with{ProcessId=checked(expected.ProcessId+1)};
  if(fault=="start")observed=observed with{StartedUtcTicks=checked(expected.StartedUtcTicks+1)};
  if(fault=="observedPath")observed=observed with{ExecutablePath=Path.Combine(Path.GetDirectoryName(expected.ExecutablePath)!,"foreign.exe")};
  if(fault=="selectedPath")selected=Path.Combine(Path.GetDirectoryName(expected.ExecutablePath)!,"foreign.exe");
  Assert.Throws<InvalidDataException>(()=>FinancialNativeEstablishedLifetime.RequireIdentity(expected,observed,selected));
 }
}
