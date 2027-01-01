using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
public sealed class HarnessFileAccessTests
{
 [Fact] public async Task Actual_static_and_stream_io_respects_subject_paths_and_immutable_source_pins()
 {
  var root=Path.Combine(Path.GetTempPath(),"ifm-w04-harness-files-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  var source=Path.Combine(root,"immutable");var corrupt=Path.Combine(root,"wrong-pin");var mutable=Path.Combine(root,"mutable");var foreign=Path.Combine(Path.GetTempPath(),"foreign-"+Guid.NewGuid().ToString("N"));
  await File.WriteAllBytesAsync(source,[1,2,3]);await File.WriteAllBytesAsync(corrupt,[1,2,3]);var h=new string('a',64);
  var session=new CaseAccessSession(new(1,new(Guid.NewGuid(),1,1,h,h),[
   new("owned-file","read",source,Bytes:3,Sha256:Convert.ToHexStringLower(SHA256.HashData(new byte[]{1,2,3}))),
   new("owned-file","read",corrupt,Bytes:3,Sha256:new string('0',64)),
   new("owned-file","write",mutable),new("owned-file","read",mutable)]),()=>{});
  NormalEffectAccess.Install(session);
  try{
   Assert.Equal(new byte[]{1,2,3},await NormalFileEffects.ReadAllBytesAsync(source));
   using(var file=NormalFileEffects.OpenRead(source)){var result=new byte[3];await file.ReadExactlyAsync(result);Assert.Equal(new byte[]{1,2,3},result);}
   await NormalFileEffects.WriteAllTextAsync(mutable,"fresh");Assert.Equal("fresh",await NormalFileEffects.ReadAllTextAsync(mutable));
   Assert.Throws<CaseAccessException>(()=>NormalFileEffects.WriteAllText(foreign,"denied"));Assert.False(File.Exists(foreign));
   await using(var lines=NormalFileEffects.ReadLinesAsync(corrupt).GetAsyncEnumerator())await Assert.ThrowsAsync<CaseAccessException>(async()=>{await lines.MoveNextAsync();});
   await Assert.ThrowsAsync<CaseAccessException>(()=>NormalFileEffects.ReadAllBytesAsync(corrupt));
   Assert.Contains(session.Snapshot().Counters,c=>c.Observed>0);
  }finally{session.Dispose();Directory.Delete(root,true);}
 }
}
