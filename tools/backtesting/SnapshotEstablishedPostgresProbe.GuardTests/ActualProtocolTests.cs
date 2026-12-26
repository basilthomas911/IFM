using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
[assembly:CollectionBehavior(DisableTestParallelization=true)]
public sealed class ActualProtocolTests
{
 [Fact]public async Task ActualProductionKernelAndClockEnterRunSealAndJoinWithoutDatabaseOrApplication()
 {
  var root=Path.GetFullPath(Path.Combine(".artifacts/sp12/established-protocol-unit",Guid.NewGuid().ToString("N")));var request=new RuntimeBindingRequest(Guid.NewGuid(),1,new string('a',64),Guid.NewGuid().ToString("N"),root,"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-component","nats-unused","component-only");var actual=new ActualPostgresProbe();await actual.RunAsync(request,root,true);Assert.True(actual.PhysicallyJoined);using var result=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"actual-protocol-component.json")));Assert.False(result.RootElement.GetProperty("DatabaseInvoked").GetBoolean());Assert.False(result.RootElement.GetProperty("NormalApplicationStarted").GetBoolean());Assert.False(result.RootElement.GetProperty("FinancialReadiness").GetBoolean());var checks=result.RootElement.GetProperty("Checks").EnumerateArray().Select(c=>c.GetString()).ToArray();Assert.Contains("ActualFinancialClockRunGenerationAndFrameIdentity",checks);Assert.Contains("ActualKernelAcceptedProtocolOnlyReplayNoApplication",checks);Assert.Contains("ActualProtocolRejectsPostSealStartup",checks);Assert.Contains("ActualProtocolPermitsEstablishedAfterSeal",checks);Assert.Contains("ActualCommandPumpJoined",checks);
 }
}
