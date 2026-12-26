using System.Text.Json;
using Ifm.FinancialPretradeController;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class PretradeProgressPublicationTests
{
 static string Root(){var p=Path.Combine(Path.GetTempPath(),"ifm-immutable-progress-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(p);return p;}
 static WorkerPinnedFile Pin(string p){var b=File.ReadAllBytes(p);return new(p,b.Length,WorkerV2Files.Hash(b));}
 static PretradeSourceProgress Value(long revision)=>new(1,new(1,Guid.NewGuid(),1,Guid.NewGuid(),1,revision,"FixturePreparation",new(DateTimeOffset.UnixEpoch,revision,"ES.MBP10",revision,checked((ulong)revision),"PreparedNativeInput",[new("ES.MBP10",revision)])),Guid.NewGuid(),WorkerV2Files.CurrentProcess(),new(Path.Combine(Path.GetTempPath(),"unused-completion-proof.json"),2,new('a',64)),true);
 [Fact]public void Real_no_delete_reader_reproduces_old_swap_failure_but_cannot_block_new_immutable_revision()
 {
  var root=Root();var first=Value(2);PretradeProgressPublication.Publish(root,first);var path=PretradeProgressPublication.Latest(root,1406)!.Path;var original=File.ReadAllBytes(path);using var held=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
  var legacyPending=Path.Combine(root,"legacy-replacement.pending");File.WriteAllBytes(legacyPending,original);
  if(OperatingSystem.IsWindows()){var failure=Record.Exception(()=>File.Move(legacyPending,path,true));Assert.NotNull(failure);Assert.True(failure is IOException or UnauthorizedAccessException);Assert.Contains(failure!.HResult&65535,new[]{5,32,33});}
  var next=Value(3);PretradeProgressPublication.Publish(root,next);var latest=PretradeProgressPublication.Latest(root,1406)!;Assert.Equal(3,latest.Revision);Assert.NotEqual(path,latest.Path);Assert.Equal(original,File.ReadAllBytes(path));Assert.Equal(3,JsonSerializer.Deserialize<PretradeSourceProgress>(File.ReadAllBytes(latest.Path),WorkerV2Files.Json)!.Progress.Revision);
 }
 [Fact]public void Latest_reads_only_bounded_names_even_when_selected_payload_is_exclusively_held()
 {
  var root=Root();PretradeProgressPublication.Publish(root,Value(2));var selected=PretradeProgressPublication.Latest(root,1406)!;using var held=new FileStream(selected.Path,FileMode.Open,FileAccess.Read,FileShare.None);Assert.Equal(selected,PretradeProgressPublication.Latest(root,1406));PretradeProgressPublication.Publish(root,Value(3));Assert.Equal(3,PretradeProgressPublication.Latest(root,1406)!.Revision);
 }
 [Fact]public void Immutable_duplicate_is_idempotent_and_conflicting_revision_is_never_overwritten()
 {
  var root=Root();var value=Value(2);PretradeProgressPublication.Publish(root,value);var path=PretradeProgressPublication.Latest(root,1)!.Path;var original=File.ReadAllBytes(path);PretradeProgressPublication.Publish(root,value);Assert.Single(Directory.EnumerateFiles(root));Assert.Equal(original,File.ReadAllBytes(path));Assert.Throws<InvalidDataException>(()=>PretradeProgressPublication.Publish(root,value with{CausalFrameCompleted=false}));Assert.Equal(original,File.ReadAllBytes(path));
 }
 [Fact]public void Declared_record_overflow_fails_without_truncating_preserved_messages()
 {var root=Root();PretradeProgressPublication.Publish(root,Value(2));PretradeProgressPublication.Publish(root,Value(3));Assert.Equal("PRETRADE.PROGRESS.RECORD_BOUND",Assert.Throws<InvalidDataException>(()=>PretradeProgressPublication.Latest(root,1)).Message);Assert.Equal(2,Directory.EnumerateFiles(root).Count());}
 [Theory][InlineData(0)][InlineData(4097)]public void Unbounded_or_empty_inventory_limits_are_rejected(int maximum)=>Assert.Throws<InvalidDataException>(()=>PretradeProgressPublication.Latest(Root(),maximum));
 [Fact]public void Oversized_payload_never_creates_a_progress_message(){var root=Root();var value=Value(2);Assert.Throws<InvalidDataException>(()=>PretradeProgressPublication.Publish(root,value with{Actual=value.Actual with{ExecutablePath=new('x',20000)}}));Assert.Empty(Directory.EnumerateFiles(root));}
 [Theory][InlineData(1406,true)][InlineData(4096,true)][InlineData(0,false)][InlineData(4097,false)]
 public void Prefix_limit_comes_from_verified_original_startup_input(int prefix,bool allowed)
 {
  var root=Root();var startup=Path.Combine(root,"startup.json");WorkerV2Files.WriteImmutable(startup,new{PrefixLastRawOrdinal=prefix});var input=Path.Combine(root,"input.json");WorkerV2Files.WriteImmutable(input,new{Version=1,Contract="FinancialPretradeChild.v1",StartupInput=Pin(startup)});if(allowed)Assert.Equal(prefix,PretradeProgressPublication.PrefixRecordBound(Pin(input)));else Assert.Throws<InvalidDataException>(()=>PretradeProgressPublication.PrefixRecordBound(Pin(input)));
 }
}
