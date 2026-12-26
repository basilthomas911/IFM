using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed class RestoreReadbackTests
{
 sealed class Fragments(byte[] bytes,int fragment):Stream
 {
  public int Reads;public Action? BeforeRead;int position;public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>bytes.Length;public override long Position{get=>position;set=>throw new NotSupportedException();}
  public override ValueTask<int> ReadAsync(Memory<byte> target,CancellationToken token=default){token.ThrowIfCancellationRequested();Reads++;BeforeRead?.Invoke();var count=Math.Min(Math.Min(fragment,target.Length),bytes.Length-position);bytes.AsMemory(position,count).CopyTo(target);position+=count;return ValueTask.FromResult(count);}
  public override int Read(byte[] b,int o,int c)=>ReadAsync(b.AsMemory(o,c)).GetAwaiter().GetResult();public override void Flush()=>throw new NotSupportedException();public override void Write(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();
 }
 [Theory][InlineData(1)][InlineData(17)][InlineData(8192)]
 public async Task FragmentedPipeIsFullyDecodedWithFencesAtBoundedLogicalReads(int fragment)
 {
  var payload=new byte[4*CaseRestoreReadback.LogicalReadBytes+17];new Random(12).NextBytes(payload);using var source=new Fragments(payload,fragment);var fences=0;
  var actual=await CaseRestoreReadback.DrainAsync(source,()=>fences++,default);Assert.Equal(payload.Length,actual.DecodedBytes);Assert.Equal(5,actual.LogicalReadBatches);Assert.Equal(payload.Length,source.Position);Assert.Equal(12,fences);Assert.True(source.Reads>fences);Assert.True(actual.PhysicalElapsedNanoseconds>=0);
 }
 [Fact]public async Task DeclaredDecodeByteBoundCannotBeExceededSilently()
 {
  using var source=new Fragments([1,2,3],1);var error=await Assert.ThrowsAsync<InvalidDataException>(()=>CaseRestoreReadback.DrainAsync(source,()=>{},default,2));Assert.Equal("RESOURCE.RETIRE.RESTORE_READBACK_BOUND",error.Message);
 }
 [Fact]public async Task OwnerLossAfterAwaitCannotProduceAReadbackProof()
 {
  using var source=new Fragments(new byte[65536],4096);var owned=true;source.BeforeRead=()=>{owned=false;};var fences=0;
  await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>CaseRestoreReadback.DrainAsync(source,()=>{fences++;if(!owned)throw new UnauthorizedAccessException("Original owner fenced");},default));Assert.Equal(2,fences);
 }
 sealed class Stalled:Stream
 {
  bool first=true;public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>throw new NotSupportedException();public override long Position{get=>0;set=>throw new NotSupportedException();}
  public override async ValueTask<int> ReadAsync(Memory<byte> target,CancellationToken token=default){if(first){first=false;target.Span[0]=1;return 1;}await Task.Delay(Timeout.Infinite,token);return 0;}
  public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();public override void Flush()=>throw new NotSupportedException();public override void Write(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();
 }
 [Fact]public async Task ShortStallHonorsOriginalCancellationWhileCoalescing()
 {
  using var source=new Stalled();using var deadline=new CancellationTokenSource(TimeSpan.FromMilliseconds(100));var timer=Stopwatch.StartNew();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>CaseRestoreReadback.DrainAsync(source,()=>{},deadline.Token));Assert.True(timer.Elapsed<TimeSpan.FromSeconds(3));
 }
 [Fact]public async Task EmptyOutputStillFencesBothSidesOfTheAwait()
 {
  using var source=new MemoryStream();var count=0;var actual=await CaseRestoreReadback.DrainAsync(source,()=>count++,default);Assert.Equal(0,actual.DecodedBytes);Assert.Equal(0,actual.LogicalReadBatches);Assert.Equal(2,count);
 }
}
