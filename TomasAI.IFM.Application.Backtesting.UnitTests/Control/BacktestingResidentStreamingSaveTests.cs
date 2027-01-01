using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
public sealed partial class BacktestingResidentStreamingSaveTests
{
 sealed class Audit(Action? materialized=null):IEsDailyRuntimeSourceAudit
 {
  public string ExtensionKey=>"ES.Daily.NativePriceMilestone.v1";
  readonly string value=new('x',450000);
  public EsDailyCanonicalValue MaterializeValue(){materialized?.Invoke();return new EsDailyCanonicalValue.String(value);}
 }
 static string DirectoryForTest()=>Path.Combine(Path.GetTempPath(),"ifm-resident-stream-save-"+Guid.NewGuid().ToString("N"));
 static BacktestingResidentSaveSnapshot Fixture(int count,Action? materialized=null,Func<int,IEsDailyRuntimeSourceAudit>? audits=null)
 {
  var id=Guid.NewGuid();var epoch=Guid.NewGuid();var owner=new EsDailyRuntimeCaptureOwner();var prepared=new EsDailyRuntimePreparedContext(Array.Empty<EsDailyStrategySnapshot>());var batches=ImmutableArray.CreateBuilder<BacktestingResidentRuntimeBatch>();var audit=new Audit(materialized);
  for(var n=1;n<=count;n++)
  {
   var trigger=new EsDailySnapshotCaptureTrigger("UnitStreamingExport","Resident/"+id.ToString("N"),Guid.NewGuid(),epoch.ToString("D"),n,1793802600000000000,1793802600000001000);
   var group=owner.Capture(trigger,null,prepared,sourceAudit:audits?.Invoke(n)??audit);
   var decisions=group.Snapshots.SelectMany(s=>Enum.GetValues<EsDailyOperator>().Select(op=>new EsDailyRuntimeDecision{Snapshot=s,Operator=op,BusinessDecision=EsDailyBusinessDecision.NotApplicable,ReasonCode="UNIT_ONLY",Explanation="Controlled typed export fixture; no financial execution."})).ToImmutableArray();
   batches.Add(new(n,new(group,decisions,450000)));
  }
  var day=new DateOnly(2026,11,4);var at=new DateTimeOffset(2026,11,4,14,30,0,TimeSpan.Zero);var run=new BacktestingRunReceipt(id,1,7,Guid.NewGuid(),"Completed",new('a',64),new('b',64),new('c',64),"Unit typed export",at,at,true);
  return new(run,Guid.NewGuid(),1,["MorningBull"],"Completed",null,null,new(),new(Guid.NewGuid(),day,day,100000,new('a',64),new('b',64)),[]){RuntimeView=new(id,1,7,epoch,count*450000L,batches.ToImmutable(),false)};
 }
 [Fact]public async Task Typed_export_above_old_limit_roundtrips_and_idempotent_retry_preserves_schema_hash_and_decisions()
 {
  var directory=DirectoryForTest();var store=new BacktestingResidentResultsFileStore(directory);var snapshot=Fixture(11);var first=await store.SaveAsync(snapshot,default);
  Assert.True(first.Bytes>18*1024*1024);Assert.True(first.Bytes<BacktestingResidentResultsFileStore.MaximumArtifactBytes);
  var file=Assert.Single(Directory.GetFiles(directory,"*.json",SearchOption.AllDirectories));var bytes=await File.ReadAllBytesAsync(file);Assert.Equal(first.Sha256,Convert.ToHexStringLower(SHA256.HashData(bytes)));
  using var doc=JsonDocument.Parse(bytes);Assert.Equal("IFM.ResidentReplayResult.v1",doc.RootElement.GetProperty("schema").GetString());
  var restored=JsonSerializer.Deserialize<BacktestingResidentSaveSnapshot>(doc.RootElement.GetProperty("snapshot"),EsDailySnapshotJson.CreateOptions())!;
  Assert.Equal(snapshot.Run,restored.Run);Assert.Equal(11,restored.View!.Batches.Length);Assert.All(restored.View.Batches,b=>{Assert.Equal(4,b.Snapshots.Length);Assert.Equal(20,b.Decisions.Length);});
  Assert.Equal(first,await store.SaveAsync(snapshot,default));Assert.Single(Directory.GetFiles(directory,"*.json",SearchOption.AllDirectories));Assert.Empty(Directory.GetFiles(directory,"*.writing",SearchOption.AllDirectories));
  await using(var altered=new FileStream(file,FileMode.Open,FileAccess.Write,FileShare.None)){altered.WriteByte((byte)'!');}
  var changed=await Assert.ThrowsAsync<InvalidDataException>(()=>store.SaveAsync(snapshot,default));Assert.Equal("BACKTEST.RESULTS.IMMUTABLE_ARTIFACT_CHANGED",changed.Message);Assert.Empty(Directory.GetFiles(directory,"*.writing",SearchOption.AllDirectories));
 }
 [Fact]public async Task Typed_overflow_uses_bounded_multipart_and_preserves_every_original_batch_and_receipt()
 {
  var directory=DirectoryForTest();var snapshot=Fixture(40);var epoch=snapshot.RuntimeView!.SourceEpoch;
  snapshot=snapshot with{FinancialView=new(snapshot.Run.RunId,epoch,3,2,7,DateTime.SpecifyKind(new(2026,11,4,14,30,0),DateTimeKind.Utc),"UNIT","USD",100000,100000,"Flat",0,true,true,[new(Guid.NewGuid(),1,"Close","unit-receipt",null,Guid.NewGuid(),"unit-order"){SnapshotId="original-snapshot",ExitReason="OriginalExit",ExitSourceOrdinal=42}])};
  var store=new BacktestingResidentResultsFileStore(directory);var first=await store.SaveAsync(snapshot,default);Assert.True(first.Bytes<BacktestingResidentResultsFileStore.MaximumArtifactBytes);
  var json=EsDailySnapshotJson.CreateOptions();var count=0;
  var restored=await BacktestingResidentArchiveReader.ReadAsync(directory,snapshot.Run.RunId,1,first,(batch,_)=>{
   var expected=BacktestingResidentRuntimeExport.UncachedBatch(snapshot.RuntimeView.Batches[count++]);Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(expected,json),JsonSerializer.SerializeToUtf8Bytes(batch,json));return ValueTask.CompletedTask;});
  Assert.Equal(40,count);Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(snapshot.FinancialView,json),JsonSerializer.SerializeToUtf8Bytes(restored.FinancialView,json));Assert.Equal(snapshot.Run,restored.Run);
  Assert.Equal(first,await store.SaveAsync(snapshot,default));Assert.Single(Directory.GetFiles(directory,"manifest.json",SearchOption.AllDirectories));Assert.Empty(Directory.GetDirectories(directory,"*.archive-writing",SearchOption.AllDirectories));Assert.Empty(Directory.GetFiles(directory,"*.writing",SearchOption.AllDirectories));
 }
 [Fact]public async Task Cancellation_during_typed_export_removes_partial_file_and_same_snapshot_can_be_retried()
 {
  var directory=DirectoryForTest();using var cancellation=new CancellationTokenSource();var calls=0;var cancel=true;var snapshot=Fixture(3,()=>{if(cancel&&++calls==2)cancellation.Cancel();});var store=new BacktestingResidentResultsFileStore(directory);
  await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.SaveAsync(snapshot,cancellation.Token));Assert.Empty(Directory.GetFiles(directory,"*",SearchOption.AllDirectories));
  cancel=false;var result=await store.SaveAsync(snapshot,default);Assert.True(result.Bytes>0);Assert.Single(Directory.GetFiles(directory,"*.json",SearchOption.AllDirectories));Assert.Empty(Directory.GetFiles(directory,"*.writing",SearchOption.AllDirectories));
 }
}
