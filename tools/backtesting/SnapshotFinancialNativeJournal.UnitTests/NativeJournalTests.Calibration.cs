using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotFinancialNativeJournal;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

public sealed partial class NativeJournalTests
{
 sealed class CalibrationFile:IDisposable
 {
  public string Root{get;}=Path.Combine(Path.GetTempPath(),"ifm-native-calibration-"+Guid.NewGuid().ToString("N"));
  public string PathName=>Path.Combine(Root,"declared-input.json");public WorkerPinnedFile Pin{get;}
  public CalibrationFile(string fault="none")
  {
   Directory.CreateDirectory(Root);var rows=fault=="rows"?new[]{new{rawOrdinal=1407UL,atr14=20d},new{rawOrdinal=1407UL,atr14=20d}}:new[]{new{rawOrdinal=1407UL,atr14=fault=="atr"?0d:20d}};
   var data=new{schema="ES.Daily.NativeFactCalibrationInput.v1",classification="SyntheticControlled",contract=fault=="contract"?"ES20270319":"ES20261218",valueDate="2026-11-04",originalSourceSha256=new string(fault=="source"?'b':'a',64),rows};
   var bytes=JsonSerializer.SerializeToUtf8Bytes(data);File.WriteAllBytes(PathName,bytes);Pin=new(PathName,bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)));
  }
  public void Dispose(){File.Delete(PathName);Directory.Delete(Root,false);}
 }
 [Fact] public void Declared_raw_row_is_held_immutable_and_never_indexed_by_native_trade_ordinal()
 {
  using var file=new CalibrationFile();var f=new Fixture();
  var held=new HeldNativeFactCalibration(file.Pin,file.Root,f.Binding,new('a',64),4096,4);
  try{
   Assert.Equal(20,held.ReadOriginalRawOrdinal(1407));Assert.Equal(file.Pin.Sha256,held.ReceiptSha256);
   Assert.Throws<InvalidDataException>(()=>held.ReadOriginalRawOrdinal(1347));
   Assert.Throws<IOException>(()=>File.WriteAllText(file.PathName,"changed input"));
  }finally{held.Dispose();}
  Assert.Throws<ObjectDisposedException>(()=>held.ReadOriginalRawOrdinal(1407));
 }
 [Theory][InlineData("contract")][InlineData("source")][InlineData("rows")][InlineData("atr")]
 public void Foreign_or_ambiguous_calibration_is_rejected_before_source_work(string fault)
 {
  using var file=new CalibrationFile(fault);var f=new Fixture();
  Assert.Throws<InvalidDataException>(()=>new HeldNativeFactCalibration(file.Pin,file.Root,f.Binding,new('a',64),4096,4));
  Assert.Equal(0,f.Native.Applies);Assert.Equal(0,f.Writer.Calls);
 }
 [Fact] public void Oversized_encoded_input_and_row_count_fail_before_typed_source_allocation()
 {
  using var file=new CalibrationFile("rows");var f=new Fixture();
  Assert.Throws<InvalidDataException>(()=>new HeldNativeFactCalibration(file.Pin,file.Root,f.Binding,new('a',64),1,4));
  Assert.Throws<InvalidDataException>(()=>new HeldNativeFactCalibration(file.Pin,file.Root,f.Binding,new('a',64),4096,1));
 }
}
