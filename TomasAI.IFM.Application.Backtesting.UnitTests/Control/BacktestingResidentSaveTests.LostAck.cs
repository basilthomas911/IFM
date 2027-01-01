using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentSaveTests
{
 sealed class LostAck(IBacktestingResidentResultStore inner):IBacktestingResidentResultStore
 {
  public int Calls;public BacktestingResidentSavedArtifact? FirstArtifact;
  public async Task<BacktestingResidentSavedArtifact> SaveAsync(BacktestingResidentSaveSnapshot snapshot,CancellationToken token)
  {Calls++;var result=await inner.SaveAsync(snapshot,token);if(Calls==1){FirstArtifact=result;throw new IOException("Controlled lost acknowledgement after immutable file publish");}return result;}
 }
 [Fact]public async Task Lost_acknowledgement_retry_verifies_the_same_immutable_file_and_no_duplicate_identity()
 {
  var directory=Path.Combine(@"D:\IFM\Backtesting\BS05-UiResults-v1\test-artifacts","lost-ack-"+Guid.NewGuid().ToString("N"));var store=new LostAck(new BacktestingResidentResultsFileStore(directory));await using var scope=new Scope(store);var s=scope.Session;var runner=new Runner((_,_)=>Task.FromResult(Result()));var executed=await Execute(s,runner,"Completed");var run=executed.Run;var terminalRevision=s.Run(run.RunId).Revision;
  var first=await s.SaveAsync(new(run.RunId,run.Generation,terminalRevision,Guid.NewGuid()));Assert.Equal("SaveFailed",first.SaveState);Assert.Single(Directory.GetFiles(directory,"*.json",SearchOption.AllDirectories));
  var saved=await s.SaveAsync(new(run.RunId,run.Generation,s.Run(run.RunId).Revision,Guid.NewGuid()),true);Assert.Equal("Saved",saved.SaveState);Assert.Equal(store.FirstArtifact,saved.SavedArtifact);var file=Assert.Single(Directory.GetFiles(directory,"*.json",SearchOption.AllDirectories));using var doc=JsonDocument.Parse(await File.ReadAllBytesAsync(file));var snapshot=doc.RootElement.GetProperty("snapshot");Assert.Equal("Completed",snapshot.GetProperty("executionOutcome").GetString());Assert.Equal(terminalRevision,snapshot.GetProperty("run").GetProperty("revision").GetInt64());Assert.Equal("2026-11-04",snapshot.GetProperty("input").GetProperty("startDate").GetString());Assert.False(snapshot.TryGetProperty("saveState",out _));Assert.Equal(1,runner.Calls);Assert.Equal(2,store.Calls);
 }
}
