using TomasAI.IFM.Application.Api.Server.Core.AccessEffects;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
public sealed class CoreFileEffectsTests
{
 [Fact] public void Default_exists_preserves_invalid_and_null_path_behavior()
 {Assert.Equal(File.Exists("\0"),CoreFileEffects.Exists("\0"));Assert.False(CoreFileEffects.Exists(null));Assert.Equal(Directory.Exists("\0"),CoreDirectoryEffects.Exists("\0"));}
 [Fact] public async Task Normal_default_preserves_atomic_replace_append_and_read_semantics()
 {
  var root=Path.Combine(Path.GetTempPath(),"ifm-core-effects-"+Guid.NewGuid().ToString("N"));
  try{
   CoreDirectoryEffects.CreateDirectory(root);var path=Path.Combine(root,"state");
   await CoreFileEffects.WriteAllTextAsync(path,"first");await CoreFileEffects.WriteAllTextAsync(path+".tmp","second");
   CoreFileEffects.Move(path+".tmp",path,true);await CoreFileEffects.AppendAllTextAsync(path,"\nthird");
   Assert.Equal("second\nthird",await CoreFileEffects.ReadAllTextAsync(path));
   using var stream=CoreFileEffects.OpenRead(path);Assert.Equal(12,stream.Length);Assert.Equal((byte)'s',stream.ReadByte());
  }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
 }
 [Fact] public void Required_guard_rejects_before_creating_an_operational_file()
 {
  var path=Path.Combine(Path.GetTempPath(),"ifm-core-denied-"+Guid.NewGuid().ToString("N"));
  AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",true);
  try{Assert.Throws<CaseAccessException>(()=>CoreFileEffects.WriteAllText(path,"must not write"));Assert.False(File.Exists(path));}
  finally{AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",false);}
 }
}
