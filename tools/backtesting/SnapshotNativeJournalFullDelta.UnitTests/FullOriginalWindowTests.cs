using System.Text.Json;
using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotNativeJournalOwner;
public class FullOriginalWindowTests
{
 static NativeFeedOwnedRequest Original(){using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"native-source-shape.json")));return doc.RootElement.GetProperty("Request").Deserialize<NativeFeedOwnedRequest>()!;}
 [Fact]public void Exact_complete_original_source_window_is_accepted_but_twenty_record_diagnostic_is_not()
 {var r=Original();NativeJournalFullSourceWindow.Require(r);Assert.Throws<InvalidDataException>(()=>NativeJournalFullSourceWindow.Require(r with{BusinessStartUtc=r.InitialUtc.AddMinutes(5),EndExclusiveUtc=r.InitialUtc.AddMinutes(20)}));}
 [Theory][InlineData("end")][InlineData("begin")][InlineData("hash")][InlineData("bytes")]
 public void Partial_or_replaced_source_cannot_be_labelled_complete(string changed)
 {var r=Original();var bad=changed switch{"end"=>r with{EndExclusiveUtc=r.EndExclusiveUtc.AddTicks(-1)},"begin"=>r with{InitialUtc=r.InitialUtc.AddTicks(1)},"hash"=>r with{Archive=r.Archive with{Sha256=new string('b',64)}},_=>r with{Archive=r.Archive with{Bytes=r.Archive.Bytes-1}}};Assert.Throws<InvalidDataException>(()=>NativeJournalFullSourceWindow.Require(bad));}
}
