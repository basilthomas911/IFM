using System.IO.Pipes;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using Ifm.SnapshotNormalQualification;
public sealed class ConsoleOwnershipTests
{
 static AttemptSupervisor Owner(){var p=NormalTransportGuardTests.Resources();var t=TimeProvider.System;return new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new string('b',64),t.GetUtcNow(),p,t),_=>{},t);}
 [Theory][InlineData(100,false)][InlineData(2097152,true)]
 public async Task RawPipeIsFullyDrainedAndBoundedlyCapturedEvenAfterOverflow(int size,bool overflow)
 {
  using var owner=Owner();var root=Path.Combine(Path.GetTempPath(),"ifm-normal-console-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  var name="ifm-normal-"+Guid.NewGuid().ToString("N");await using var server=new NamedPipeServerStream(name,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);await using var client=new NamedPipeClientStream(".",name,PipeDirection.Out,PipeOptions.Asynchronous);
  using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));var wait=server.WaitForConnectionAsync(deadline.Token);await client.ConnectAsync(deadline.Token);await wait;
  using var reader=new StreamReader(server);var output=Path.Combine(root,"log.bin");var capture=NormalAuditConsoleCapture.DrainAsync(reader,output,owner,deadline.Token);owner.TrackEstablishedEffect(capture);
  var data=new byte[size];for(var i=0;i<data.Length;i++)data[i]=(byte)(i%251);
  var writer=Task.Run(async()=>{await client.WriteAsync(data,deadline.Token);await client.FlushAsync(deadline.Token);await client.DisposeAsync();},deadline.Token);owner.TrackEstablishedEffect(writer);
  var result=await capture.WaitAsync(deadline.Token);await writer;Assert.True(await owner.JoinAsync(deadline.Token));
  Assert.True(result.EofObserved);Assert.Equal(size,result.TotalBytes);Assert.Equal(Math.Min(size,1048576),result.CapturedBytes);Assert.Equal(overflow,result.Overflow);Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(data)),result.FullStreamSha256);
  Assert.Equal(Math.Min(size,1048576),new FileInfo(output).Length);Assert.Equal(0,owner.Snapshot().UnjoinedEffects);Assert.False(owner.Snapshot().UntrackedPhysicalEffects);
  if(overflow)Assert.NotNull(owner.Snapshot().Failure);else Assert.Null(owner.Snapshot().Failure);
 }
}
