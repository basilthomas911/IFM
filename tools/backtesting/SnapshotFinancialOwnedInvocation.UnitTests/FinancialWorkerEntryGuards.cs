using System.Text.Json;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class FinancialWorkerEntryGuards
{
 sealed class NoEffectsComposition:IFinancialOwnedCompositionFactory{public IFinancialWorkerLifetimeBoundary LifetimeBoundary=>throw new Exception("No lifetime owner should be resolved before admission");public int Calls;public IFinancialOwnedRuntimeAdapters Create(FinancialOwnedInvocationEnvelope e,SnapshotRuntimeProfileBinding p,AttemptSupervisor o,IFinancialOwnedWorkerControl c){Calls++;throw new Exception("Must not create an adapter");}}
 [Fact]public async Task FalseAdmissionProducesBlockedReportWithoutOwnerOrComposition()
 {
  var(e,_)=FinancialCommandIdentityTests.Data();var root=Path.Combine(Path.GetTempPath(),"ifm-financial-cli-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var input=Path.Combine(root,"envelope.json");var output=Path.Combine(root,"report.json");var bytes=JsonSerializer.SerializeToUtf8Bytes(e,WorkerV2Files.Json);File.WriteAllBytes(input,bytes);var factory=new NoEffectsComposition();
  Assert.Equal(2,await FinancialOwnedWorkerEntry.RunAsync(["--run",input,WorkerV2Files.Hash(bytes),output],factory));Assert.Equal(0,factory.Calls);using var report=JsonDocument.Parse(File.ReadAllBytes(output));Assert.False(report.RootElement.GetProperty("Accepted").GetBoolean());Assert.False(report.RootElement.GetProperty("DriverEntered").GetBoolean());Assert.Equal("Envelope",report.RootElement.GetProperty("Phase").GetString());
 }
 [Fact]public async Task OutputOverwriteRejectsBeforeAnyCompositionOrEnvelopeRead()
 {var file=Path.GetTempFileName();var factory=new NoEffectsComposition();await Assert.ThrowsAsync<ArgumentException>(()=>FinancialOwnedWorkerEntry.RunAsync(["--run","absent.json",new('a',64),file],factory));Assert.Equal(0,factory.Calls);}
}
