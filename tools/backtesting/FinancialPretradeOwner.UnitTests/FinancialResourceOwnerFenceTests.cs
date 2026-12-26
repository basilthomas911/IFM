using System.Text.Json;
using Ifm.SnapshotFinancialAggregateAdapter;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
public sealed class FinancialResourceOwnerFenceTests
{
 [Fact]public void Actual_access_fence_rethrows_same_original_exception_and_retains_only_first_cause()
 {
  var root=Path.Combine(Path.GetTempPath(),"ifm-owner-fence-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  var original=new InvalidOperationException("Actual original owner failed");var current=original;var calls=0;
  var fence=FinancialResourceOwnerFenceDiagnostics.Wrap(()=>throw current,root,()=>{calls++;return new{ExactGlobalControl=true};});
  using var access=new CaseAccessSession(new(1,new(Guid.NewGuid(),1,1,new('a',64),new('b',64)),[new("nats-application","connect","nats://127.0.0.1:14222/original")]),fence);
  Assert.Same(original,Assert.Throws<InvalidOperationException>(()=>access.Require("nats-application","nats://127.0.0.1:14222/original","connect")));
  Assert.Equal("ACCESS.OWNER_FENCED",access.Snapshot().FaultCode);var path=Path.Combine(root,"financial-resource-owner-first-failure.json");var first=File.ReadAllBytes(path);
  current=new InvalidOperationException("Later unrelated failure");Assert.Same(current,Assert.Throws<InvalidOperationException>(fence));Assert.Equal(first,File.ReadAllBytes(path));Assert.Equal(1,calls);
  var proof=JsonDocument.Parse(first).RootElement;Assert.Equal(original.Message,proof.GetProperty("OriginalMessage").GetString());Assert.True(proof.GetProperty("OriginalExceptionRethrown").GetBoolean());Assert.False(proof.GetProperty("FinancialAuthorityInferred").GetBoolean());
 }
 [Fact]public void Failed_diagnostic_does_not_mask_original_and_has_separate_bounded_evidence()
 {
  var root=Path.Combine(Path.GetTempPath(),"ifm-owner-fence-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var original=new InvalidOperationException(new string('x',10000));
  var fence=FinancialResourceOwnerFenceDiagnostics.Wrap(()=>throw original,root,()=>throw new IOException("diagnostic-only failure"));Assert.Same(original,Assert.Throws<InvalidOperationException>(fence));
  var proof=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"financial-resource-owner-diagnostic-failed.json"))).RootElement;Assert.Equal(2048,proof.GetProperty("OriginalMessage").GetString()!.Length);Assert.Equal("diagnostic-only failure",proof.GetProperty("DiagnosticMessage").GetString());Assert.True(proof.GetProperty("OriginalExceptionRethrown").GetBoolean());
 }
}
