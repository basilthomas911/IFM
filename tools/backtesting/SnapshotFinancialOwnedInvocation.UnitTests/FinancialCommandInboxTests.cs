using Ifm.SnapshotFinancialOwnedInvocation;
public sealed class FinancialCommandInboxTests
{
 [Fact]public void Duplicate_operation_preserves_its_first_bytes()
 {
  var inbox=new FinancialCommandInbox(2);var id=Guid.NewGuid();
  Assert.True(inbox.Observe(id,"original"u8));Assert.False(inbox.Observe(id,"original"u8));
  Assert.Throws<InvalidDataException>(()=>inbox.Observe(id,"altered"u8));
  Assert.False(inbox.Observe(id,"original"u8));
 }
 [Fact]public void Seen_operations_remain_bounded_after_command_files_disappear()
 {
  var inbox=new FinancialCommandInbox(1);var id=Guid.NewGuid();Assert.True(inbox.Observe(id,"one"u8));
  Assert.Throws<InvalidDataException>(()=>inbox.Observe(Guid.NewGuid(),"two"u8));
  Assert.False(inbox.Observe(id,"one"u8));
 }
 [Fact]public void Excess_directory_entries_are_rejected_without_collecting_an_unbounded_roster()
 {
  var path=Path.Combine(Path.GetTempPath(),"ifm-financial-inbox-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(path);
  try{for(var i=0;i<4;i++)File.WriteAllText(Path.Combine(path,i+".json"),"{}");Assert.Throws<InvalidDataException>(()=>new FinancialCommandInbox(2).ReadPaths(path));}
  finally{foreach(var file in Directory.EnumerateFiles(path))File.Delete(file);Directory.Delete(path);}
 }
}
