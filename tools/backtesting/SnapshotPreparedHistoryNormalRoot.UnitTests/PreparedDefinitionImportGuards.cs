using Ifm.SnapshotPreparedHistoryNormalRoot;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class PreparedDefinitionImportGuards
{
 static PreparedDefinitionImport Good()
 {var root=Path.GetTempPath();var h=new string('a',64);return new(1,new(2026,11,4),"ES20261218","ESZ6",10252,1,new(Path.Combine(root,"controlled-original.zst"),937,h),new("GLBX.MDP3",h,Path.Combine(root,"controlled-prepared.jsonl"),114100,new('b',64)),new(Path.Combine(root,"controlled-native.exe"),100,new('c',64)));}
 [Fact]public void Explicit_shape_validation_opens_no_files_or_native_process()=>PreparedDefinitionImportRules.Validate(Good());
 [Theory][InlineData("date")][InlineData("contract")][InlineData("symbol")][InlineData("instrument")][InlineData("publisher")][InlineData("dataset")][InlineData("lineage")][InlineData("size")][InlineData("hash")][InlineData("native")]
 public void Missing_or_foreign_metadata_rejects_before_the_actual_import_owner(string fault)
 {
  var r=Good();r=fault switch{"date"=>r with{ValueDate=default},"contract"=>r with{Contract="VX20261218"},"symbol"=>r with{ProviderSymbol=""},"instrument"=>r with{Instrument=0},"publisher"=>r with{Publisher=0},"dataset"=>r with{Prepared=r.Prepared with{Dataset="XCBF.PITCH"}},"lineage"=>r with{Prepared=r.Prepared with{SourceSha256=new('d',64)}},"size"=>r with{Prepared=r.Prepared with{PreparedLength=67108865}},"hash"=>r with{Original=r.Original with{Sha256="Unknown"}},_=>r with{NativeExecutable=r.NativeExecutable with{Bytes=0}}};Assert.Throws<InvalidDataException>(()=>PreparedDefinitionImportRules.Validate(r));
 }
}
