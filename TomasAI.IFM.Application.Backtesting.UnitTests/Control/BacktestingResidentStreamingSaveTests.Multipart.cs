using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
public sealed partial class BacktestingResidentStreamingSaveTests
{
 [Fact]public void Multipart_original_records_are_fenced_to_run_source_snapshot_and_all_five_operator_slots()
 {
  var snapshot=Fixture(1);var source=snapshot.RuntimeView!.Batches[0];var batch=BacktestingResidentRuntimeExport.UncachedBatch(source);var run=snapshot.Run.RunId;var epoch=snapshot.RuntimeView.SourceEpoch;var group=source.Result.Group.GroupId;
  void Require(BacktestingResidentResultBatch value,Guid? r=null,Guid? e=null)=>BacktestingResidentMultipartArchive.RequireScopedBatch(value,1,r??run,e??epoch,group,new(StringComparer.Ordinal));
  Require(batch);
  Assert.Throws<InvalidDataException>(()=>Require(batch,Guid.NewGuid()));Assert.Throws<InvalidDataException>(()=>Require(batch,e:Guid.NewGuid()));
  Assert.Throws<InvalidDataException>(()=>Require(batch with{Snapshots=batch.Snapshots.SetItem(1,batch.Snapshots[0])}));
  Assert.Throws<InvalidDataException>(()=>Require(batch with{Decisions=batch.Decisions.RemoveAt(19)}));
  Assert.Throws<InvalidDataException>(()=>Require(batch with{Decisions=batch.Decisions.SetItem(4,batch.Decisions[4] with{Operator=batch.Decisions[0].Operator})}));
  Assert.Throws<InvalidDataException>(()=>Require(batch with{Decisions=batch.Decisions.SetItem(0,batch.Decisions[0] with{Identity=batch.Snapshots[1].Identity})}));
  Assert.Throws<InvalidDataException>(()=>Require(batch with{FinancialHandoff=new("UnitOnly",Guid.NewGuid())}));
  Require(batch with{FinancialHandoff=new("UnitOnly",group)});
  var seen=new HashSet<string>(StringComparer.Ordinal);BacktestingResidentMultipartArchive.RequireScopedBatch(batch,1,run,epoch,group,seen);Assert.Throws<InvalidDataException>(()=>BacktestingResidentMultipartArchive.RequireScopedBatch(batch,1,run,epoch,group,seen));
  Assert.Throws<InvalidDataException>(()=>BacktestingResidentMultipartArchive.RequireHeader(snapshot with{AuditStatus=new(Guid.NewGuid(),epoch,"UnitOnly",0,0,0,0,0)},epoch));
 }
 sealed class RandomAudit:IEsDailyRuntimeSourceAudit
 {
  readonly string value=Convert.ToBase64String(RandomNumberGenerator.GetBytes(337500));
  public string ExtensionKey=>"ES.Daily.NativePriceMilestone.v1";
  public EsDailyCanonicalValue MaterializeValue()=>new EsDailyCanonicalValue.String(value);
 }
 [Fact]public async Task Multipart_stored_byte_cap_rejects_incompressible_output_and_removes_staging()
 {
  var directory=DirectoryForTest();var snapshot=Fixture(52,audits:_=>new RandomAudit());
  var error=await Assert.ThrowsAsync<InvalidDataException>(()=>BacktestingResidentMultipartArchive.SaveAsync(directory,snapshot,default));
  Assert.Equal("BACKTEST.RESIDENT.ARCHIVE_STORED_LIMIT",error.Message);Assert.Empty(Directory.GetFiles(directory,"*",SearchOption.AllDirectories));Assert.Empty(Directory.GetDirectories(directory,"*.archive-writing",SearchOption.AllDirectories));
 }
 [Fact]public async Task Multipart_expanded_aggregate_cap_rejects_high_compression_output_without_partial_artifact()
 {
  var directory=DirectoryForTest();var error=await Assert.ThrowsAsync<InvalidDataException>(()=>BacktestingResidentMultipartArchive.SaveAsync(directory,Fixture(300),default));
  Assert.Equal("BACKTEST.RESIDENT.ARCHIVE_EXPANDED_LIMIT",error.Message);Assert.Empty(Directory.GetFiles(directory,"*",SearchOption.AllDirectories));Assert.Empty(Directory.GetDirectories(directory,"*.archive-writing",SearchOption.AllDirectories));
 }
 [Fact]public async Task Multipart_cancellation_cleans_staging_and_preserves_retry_of_same_frozen_snapshot()
 {
  var directory=DirectoryForTest();using var cancellation=new CancellationTokenSource();var calls=0;var cancel=true;var snapshot=Fixture(3,()=>{if(cancel&&++calls==2)cancellation.Cancel();});
  await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>BacktestingResidentMultipartArchive.SaveAsync(directory,snapshot,cancellation.Token));Assert.Empty(Directory.GetFiles(directory,"*",SearchOption.AllDirectories));Assert.Empty(Directory.GetDirectories(directory,"*.archive-writing",SearchOption.AllDirectories));
  cancel=false;var artifact=await BacktestingResidentMultipartArchive.SaveAsync(directory,snapshot,default);var count=0;
  await BacktestingResidentArchiveReader.ReadAsync(directory,snapshot.Run.RunId,1,artifact,(_,_)=>{count++;return ValueTask.CompletedTask;});Assert.Equal(3,count);
 }
 [Fact]public async Task Multipart_tamper_fences_and_manifest_budget_checks_precede_batch_delivery()
 {
  var directory=DirectoryForTest();var snapshot=Fixture(1);var artifact=await BacktestingResidentMultipartArchive.SaveAsync(directory,snapshot,default);var archive=Assert.Single(Directory.GetDirectories(directory,"*.archive",SearchOption.AllDirectories));
  var part=Assert.Single(Directory.GetFiles(archive,"*.gz"));var original=await File.ReadAllBytesAsync(part);var changed=(byte[])original.Clone();changed[changed.Length/2]^=1;await File.WriteAllBytesAsync(part,changed);var delivered=0;
  var error=await Assert.ThrowsAsync<InvalidDataException>(()=>BacktestingResidentArchiveReader.ReadAsync(directory,snapshot.Run.RunId,1,artifact,(_,_)=>{delivered++;return ValueTask.CompletedTask;}));Assert.Equal("BACKTEST.RESIDENT.ARCHIVE_PART_CHANGED",error.Message);Assert.Equal(0,delivered);
  await File.WriteAllBytesAsync(part,original);var manifestPath=Path.Combine(archive,"manifest.json");var originalManifest=await File.ReadAllBytesAsync(manifestPath);
  var node=JsonNode.Parse(originalManifest)!;node["parts"]![0]!["expandedBytes"]=BacktestingResidentMultipartArchive.MaximumPartExpandedBytes+1;var oversized=JsonSerializer.SerializeToUtf8Bytes(node);await File.WriteAllBytesAsync(manifestPath,oversized);var newHash=Convert.ToHexStringLower(SHA256.HashData(oversized));
  var changedArtifact=artifact with{Revision=newHash,Sha256=newHash,Bytes=artifact.Bytes-originalManifest.Length+oversized.Length};
  error=await Assert.ThrowsAsync<InvalidDataException>(()=>BacktestingResidentMultipartArchive.ReadDirectoryAsync(archive,snapshot.Run.RunId,1,changedArtifact,(_,_)=>{delivered++;return ValueTask.CompletedTask;},default));Assert.Equal("BACKTEST.RESIDENT.ARCHIVE_PART_INVALID",error.Message);Assert.Equal(0,delivered);
  await File.WriteAllBytesAsync(manifestPath,originalManifest);
  error=await Assert.ThrowsAsync<InvalidDataException>(()=>BacktestingResidentMultipartArchive.ReadDirectoryAsync(archive,Guid.NewGuid(),1,artifact,static(_,_)=>ValueTask.CompletedTask,default));Assert.Equal("BACKTEST.RESIDENT.ARCHIVE_SCOPE_OR_PART_LIMIT",error.Message);
  node=JsonNode.Parse(originalManifest)!;node["parts"]![0]!["file"]="../outside.json.gz";var traversal=JsonSerializer.SerializeToUtf8Bytes(node);await File.WriteAllBytesAsync(manifestPath,traversal);newHash=Convert.ToHexStringLower(SHA256.HashData(traversal));changedArtifact=artifact with{Revision=newHash,Sha256=newHash,Bytes=artifact.Bytes-originalManifest.Length+traversal.Length};
  error=await Assert.ThrowsAsync<InvalidDataException>(()=>BacktestingResidentMultipartArchive.ReadDirectoryAsync(archive,snapshot.Run.RunId,1,changedArtifact,static(_,_)=>ValueTask.CompletedTask,default));Assert.Equal("BACKTEST.RESIDENT.ARCHIVE_PART_INVALID",error.Message);
 }
 [Fact]public async Task Multipart_part_count_is_bounded_before_materialization_and_legacy_reader_still_works()
 {
  var snapshot=Fixture(1);var directory=DirectoryForTest();var tooMany=snapshot with{RuntimeView=snapshot.RuntimeView! with{Batches=System.Collections.Immutable.ImmutableArray.CreateRange(Enumerable.Repeat(snapshot.RuntimeView.Batches[0],4097))}};
  var error=await Assert.ThrowsAsync<InvalidDataException>(()=>BacktestingResidentMultipartArchive.SaveAsync(directory,tooMany,default));Assert.Equal("BACKTEST.RESIDENT.ARCHIVE_SCOPE_OR_PART_LIMIT",error.Message);Assert.False(Directory.Exists(directory));
  var artifact=await new BacktestingResidentResultsFileStore(directory).SaveAsync(snapshot,default);var count=0;var restored=await BacktestingResidentArchiveReader.ReadAsync(directory,snapshot.Run.RunId,1,artifact,(_,_)=>{count++;return ValueTask.CompletedTask;});Assert.Equal(1,count);Assert.Equal(snapshot.Run,restored.Run);Assert.Single(Directory.GetFiles(directory,"*.json",SearchOption.AllDirectories));
 }
}
