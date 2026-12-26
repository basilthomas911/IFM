using System.IO.Pipes;
using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed class ConsoleCancellationTests
{
 [Fact]public async Task ActualIdlePipeCancellationJoinsPhysicalReadAndPreservesFile()
 {
  var p=NormalTransportGuardTests.Resources();var clock=TimeProvider.System;using var owner=new AttemptSupervisor(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new string('b',64),clock.GetUtcNow(),p,clock),_=>{},clock);
  var name="ifm-cancel-"+Guid.NewGuid().ToString("N");await using var server=new NamedPipeServerStream(name,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);await using var client=new NamedPipeClientStream(".",name,PipeDirection.Out,PipeOptions.Asynchronous);
  using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));var connected=server.WaitForConnectionAsync(deadline.Token);await client.ConnectAsync(deadline.Token);await connected;
  var path=Path.Combine(Path.GetTempPath(),"ifm-cancel-log-"+Guid.NewGuid().ToString("N"));using var cancel=new CancellationTokenSource();using var reader=new StreamReader(server);
  var capture=NormalAuditConsoleCapture.DrainAsync(reader,path,owner,cancel.Token);owner.TrackEstablishedEffect(capture);cancel.Cancel();
  await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>capture);Assert.True(await owner.JoinAsync(deadline.Token));Assert.Equal(0,owner.Snapshot().UnjoinedEffects);Assert.False(owner.Snapshot().UntrackedPhysicalEffects);Assert.True(File.Exists(path));Assert.Equal(0,new FileInfo(path).Length);
 }
}
