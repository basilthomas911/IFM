using System.Security.Cryptography;using TomasAI.IFM.Application.Api.Server.Core.AccessEffects;using TomasAI.IFM.Application.Backtesting.CaseAccess;using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed class CoreConstructorTests
{
 [Fact] public async Task Ordinary_constructors_preserve_BCL_modes_name_position_async_sharing_and_sealed_disposal()
 {
  var root=Path.Combine(Path.GetTempPath(),"ifm-core-v2-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  try{
   foreach(var mode in new[]{FileMode.CreateNew,FileMode.Create,FileMode.OpenOrCreate,FileMode.Open,FileMode.Truncate,FileMode.Append})
   {
    var expected=Path.Combine(root,mode+".bcl");var actual=Path.Combine(root,mode+".candidate");if(mode is FileMode.Open or FileMode.Truncate or FileMode.Append){File.WriteAllText(expected,"seed");File.WriteAllText(actual,"seed");}
    var access=mode==FileMode.Append?FileAccess.Write:FileAccess.ReadWrite;
    using(var bcl=new FileStream(expected,mode,access,FileShare.Read))using(var core=new CoreFileStream(actual,mode,access,FileShare.Read)){Assert.Equal(Path.GetFullPath(actual),core.Name);Assert.Equal(bcl.Position,core.Position);if(mode==FileMode.Append){Assert.Throws<IOException>(()=>bcl.Seek(0,SeekOrigin.Begin));Assert.Throws<IOException>(()=>core.Seek(0,SeekOrigin.Begin));Assert.Throws<IOException>(()=>bcl.SetLength(0));Assert.Throws<IOException>(()=>core.SetLength(0));}bcl.Write(new byte[]{1,2});core.Write(new byte[]{1,2});Assert.Equal(bcl.Position,core.Position);}
    Assert.Equal(File.ReadAllBytes(expected),File.ReadAllBytes(actual));
   }
   var invalid=Path.Combine(root,"invalid");Assert.Throws<ArgumentOutOfRangeException>(()=>new CoreFileStream(invalid,FileMode.Create,FileAccess.ReadWrite,FileShare.None,-1));Assert.False(File.Exists(invalid));
   var shared=Path.Combine(root,"shared");using(var core=new CoreFileStream(shared,FileMode.Create,FileAccess.ReadWrite,FileShare.None)){Assert.Throws<IOException>(()=>new FileStream(shared,FileMode.Open,FileAccess.Read,FileShare.ReadWrite));}using(var reopened=new FileStream(shared,FileMode.Open,FileAccess.Read))Assert.Equal(0,reopened.Length);
   var asyncPath=Path.Combine(root,"async");await using(var core=new CoreFileStream(asyncPath,FileMode.Create,FileAccess.ReadWrite,FileShare.Read,4096,FileOptions.Asynchronous)){Assert.True(core.IsAsync);await core.WriteAsync(new byte[]{1,2,3});}Assert.Equal(3,new FileInfo(asyncPath).Length);
   var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"resources.json"));var profile=SupervisionProfile.Read(bytes,Convert.ToHexStringLower(SHA256.HashData(bytes)));var time=new ManualPhysicalTime();using var supervisor=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),new string('a',64),time.GetUtcNow(),profile,time),_=>{},time);var failAfterOpen=false;var fences=0;using var session=new CaseAccessSession(new(1,new(Guid.NewGuid(),1,1,new string('a',64),new string('b',64)),new[]{new CaseAccessRule("owned-file","read",root,true),new CaseAccessRule("owned-file","write",root,true)}),()=>{if(failAfterOpen&&++fences>=4)throw new InvalidOperationException("fixture-owner-lost-after-open");},new SupervisorEffectObserver(supervisor));NormalEffectAccess.Install(session);
   var disposePath=Path.Combine(root,"sealed-disposal");using var buffered=new CoreFileStream(disposePath,FileMode.Create,FileAccess.Write,FileShare.Read);buffered.WriteByte(42);var failedOpen=Path.Combine(root,"failed-after-open");failAfterOpen=true;fences=0;Assert.Throws<InvalidOperationException>(()=>new CoreFileStream(failedOpen,FileMode.Create,FileAccess.ReadWrite,FileShare.None));failAfterOpen=false;using(var probe=new FileStream(failedOpen,FileMode.Open,FileAccess.ReadWrite,FileShare.None))Assert.Equal(0,probe.Length);session.Seal();supervisor.SealAdmission();buffered.Dispose();Assert.Equal(new byte[]{42},File.ReadAllBytes(disposePath));Assert.Equal(0,supervisor.Snapshot().UnjoinedEffects);
  }finally{Directory.Delete(root,true);}
 }
}
