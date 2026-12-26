using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
public class MaterializationAccessTests
{
 [Fact]public async Task DeniedInnerFileIsNeverCreated()
 {
  var root=Path.Combine(Path.GetTempPath(),"ifm-materialize-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);try{var path=Path.Combine(root,"source.json");var port=new ReplayMaterializationAccess((cap,destination,mode)=>throw new UnauthorizedAccessException("Denied inner file"));await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>ReplayBindingMaterializer.WriteNew(path,[1,2,3],CancellationToken.None,port));Assert.False(File.Exists(path));}finally{Directory.Delete(root,true);}
 }
 [Fact]public async Task LostFenceAfterInputAwaitPreventsNextWrite()
 {
  var data=new byte[1000];Random.Shared.NextBytes(data);var calls=0;using var input=new MemoryStream(data);using var output=new MemoryStream();await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>PreparedHistoryBundle.CopyVerifiedPayloadAsync(input,output,data.Length,Convert.ToHexStringLower(SHA256.HashData(data)),CancellationToken.None,()=>{if(++calls==2)throw new UnauthorizedAccessException("Lease changed while reading");}));Assert.Equal(0,output.Length);Assert.Equal(2,calls);
 }
 [Fact]public async Task WrittenOriginalRemainsWithoutNextStepWhenPostWriteFenceFails()
 {
  var root=Path.Combine(Path.GetTempPath(),"ifm-materialize-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);try{var path=Path.Combine(root,"source.json");var calls=0;var port=new ReplayMaterializationAccess((cap,destination,mode)=>{if(++calls==2)throw new UnauthorizedAccessException("New epoch");});await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>ReplayBindingMaterializer.WriteNew(path,[1,2,3],CancellationToken.None,port));Assert.Equal(new byte[]{1,2,3},File.ReadAllBytes(path));Assert.False(File.Exists(Path.Combine(root,"materialization-complete.json")));}finally{Directory.Delete(root,true);}
 }
}
