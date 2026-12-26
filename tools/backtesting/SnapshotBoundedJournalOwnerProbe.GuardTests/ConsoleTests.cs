using Ifm.Sp12RootConsoleV2;
using System.Security.Cryptography;
public sealed class ConsoleTests
{
 static string Output()=>Path.GetFullPath(Path.Combine(".artifacts/sp12/root-console-fixtures",Guid.NewGuid().ToString("N"),"capture.bin"));
 static Capture Start(Stream input,CaptureBudget budget,out string path){path=Output();Directory.CreateDirectory(Path.GetDirectoryName(path)!);return new(input,path,budget);}
 [Fact]public async Task Exact_console_cap_preserves_full_bytes_hash_and_eof()
 {
  var bytes=new byte[1048576];Array.Fill(bytes,(byte)42);var budget=new CaptureBudget(1048576);var capture=Start(new MemoryStream(bytes),budget,out var path);var value=await capture.Completion;Assert.True(value.EofObserved);Assert.False(value.Overflow);Assert.False(budget.Overflow);Assert.Null(value.FailureCategory);Assert.Equal(bytes.Length,value.CapturedBytes);Assert.Equal(bytes.Length,new FileInfo(path).Length);Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)),value.FullStreamSha256);
 }
 [Fact]public async Task Two_large_streams_share_one_capture_cap_but_both_fully_drain_and_hash()
 {
  var bytes=new byte[8*1048576];Array.Fill(bytes,(byte)85);var budget=new CaptureBudget(1048576);var first=Start(new MemoryStream(bytes),budget,out var a);var second=Start(new MemoryStream(bytes),budget,out var b);var results=await Task.WhenAll(first.Completion,second.Completion);Assert.True(budget.Overflow);Assert.Equal(1048576,new FileInfo(a).Length+new FileInfo(b).Length);Assert.Equal(1048576,results.Sum(r=>r.CapturedBytes));Assert.All(results,r=>{Assert.True(r.EofObserved);Assert.Null(r.FailureCategory);Assert.Equal(bytes.Length,r.TotalBytes);Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)),r.FullStreamSha256);});
 }
 [Fact]public async Task Cancellation_joins_a_stalled_read_and_does_not_claim_eof()
 {
  var stream=new Stalled();var capture=Start(stream,new CaptureBudget(1048576),out var path);await stream.Entered.Task;capture.CancelAndCloseInput();var result=await capture.Completion.WaitAsync(TimeSpan.FromSeconds(2));Assert.False(result.EofObserved);Assert.NotNull(result.FailureCategory);Assert.Equal(0,stream.Pending);Assert.Equal(0,new FileInfo(path).Length);
 }
 sealed class Stalled:Stream
 {
  public readonly TaskCompletionSource Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);public int Pending;
  public override async Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token){Interlocked.Increment(ref Pending);Entered.TrySetResult();try{await Task.Delay(Timeout.Infinite,token);return 0;}finally{Interlocked.Decrement(ref Pending);}}
  public override bool CanRead=>true;public override bool CanWrite=>false;public override bool CanSeek=>false;public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}public override void Flush()=>throw new NotSupportedException();public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();public override void Write(byte[] b,int o,int c)=>throw new NotSupportedException();
 }
}
