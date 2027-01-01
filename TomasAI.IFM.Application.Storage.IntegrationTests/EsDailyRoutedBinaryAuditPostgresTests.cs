using System.Collections.Immutable;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using Xunit;
namespace TomasAI.IFM.Application.Storage.IntegrationTests;
/// <summary>Opt-in unique-database proof. Never use an IFM application/financial database.</summary>
public sealed class EsDailyRoutedBinaryAuditPostgresTests
{
 static string Connection()
 {
  var path=Environment.GetEnvironmentVariable("IFM_ROUTER_POSTGRES_CONTEXT")??throw new InvalidOperationException("Explicit isolated router PostgreSQL context required.");using var d=JsonDocument.Parse(File.ReadAllBytes(path));var r=d.RootElement;var database=r.GetProperty("Database").GetString()!;var user=r.GetProperty("Username").GetString()!;if(!database.StartsWith("ifm_routerr21_",StringComparison.Ordinal)||database!=user||r.GetProperty("Host").GetString()!="127.0.0.1"||r.GetProperty("Port").GetInt32()!=64082)throw new InvalidOperationException("Only the unique authorized router test database is permitted.");return new NpgsqlConnectionStringBuilder{Host="127.0.0.1",Port=64082,Database=database,Username=user,Password=r.GetProperty("Password").GetString(),Pooling=false,Timeout=10,CommandTimeout=15}.ConnectionString;
 }
 static EsDailyBinaryAuditEvaluation Evaluation(EsDailyRouteKind kind,EsDailyBinaryAuditScope scope,long ordinal)
 {
  var trigger=new EsDailySnapshotCaptureTrigger(scope.Namespace,scope.EvaluationScopeId,Guid.NewGuid(),scope.SourceEpoch.ToString("D"),ordinal,ordinal,ordinal,GeneratedNs:ordinal);
  var group=new EsDailyRuntimeCaptureOwner().Capture(trigger,null,new EsDailyRuntimePreparedContext(Array.Empty<EsDailyStrategySnapshot>()),null,null,null,routing:new(kind,"ROUTING.POSTGRES.TEST","Exact original routing explanation.",kind==EsDailyRouteKind.Selected?EsDailyStrategyCode.MorningBull:null));
  ImmutableArray<EsDailyRuntimeDecision> decisions=group.Snapshots.IsEmpty?[]:[new(){Snapshot=group.Snapshots[0],Operator=EsDailyOperator.RegimeDiscovery,BusinessDecision=EsDailyBusinessDecision.NotEligible,ReasonCode="REGIME.POSTGRES.TEST",Explanation="Actual source regime failed its required condition."}];return EsDailyRuntimeBinaryAuditEvidence.Capture(new(group,decisions,4096)).Single();
 }
 [Fact]
 public async Task Actual_binary_copy_commits_mixed_and_route_only_records_then_reload_pages_details_and_immutable_retry_checks()
 {
  var connection=Connection();await using(var db=new NpgsqlConnection(connection)){await db.OpenAsync();await using var create=new NpgsqlCommand(EsDailyBinaryAuditSchema.Create,db);await create.ExecuteNonQueryAsync();}
  var baseSettings=new NpgsqlConnectionStringBuilder(connection);baseSettings.Remove("Username");baseSettings.Remove("Password");var settings=new DbConnectionSettings().Add(EventSourceActorDbContext.EventSourceActorDbConnection,baseSettings.ConnectionString,"System.Data.Postgres");var writer=new EsDailyBinaryAuditWriter(new PostgresEventTransaction(settings));var scope=new EsDailyBinaryAuditScope("RouterPostgres",Guid.NewGuid().ToString("D"),Guid.NewGuid());var selected=Evaluation(EsDailyRouteKind.Selected,scope,1);var error=Evaluation(EsDailyRouteKind.Error,scope,2);var blocked=Evaluation(EsDailyRouteKind.BlockedNoTrade,scope,3);EsDailyBinaryAuditEvaluation[] mixed=[selected,error,blocked];
  var receipt=await writer.AppendAsync(mixed,scope);Assert.True(receipt.Committed);Assert.Equal(1,receipt.Snapshots);Assert.Equal(1,receipt.Decisions);Assert.Equal(1,receipt.Finalized);Assert.Equal(2,receipt.RoutingRecords);Assert.Equal(5,receipt.SourceEvents);
  var reader=new EsDailyBinaryAuditReader(connection);var counts=await reader.CountsAsync(scope);Assert.Equal(1,counts.Snapshots);Assert.Equal(1,counts.Decisions);Assert.Equal(1,counts.Finalized);Assert.Equal(2,counts.RoutingRecords);Assert.Equal(5,counts.SourceEvents);Assert.Equal(3,await reader.CountStrategiesAsync(scope,["MorningBull"]));
  var first=await reader.PageAsync(scope,["MorningBull"],0,1);var second=await reader.PageAsync(scope,["MorningBull"],1,1);var third=await reader.PageAsync(scope,["MorningBull"],2,1);Assert.Single(first);Assert.Single(second);Assert.Single(third);Assert.Null(first[0].Routing);Assert.Single(first[0].Decisions);Assert.Equal(EsDailyRouteKind.Error,second[0].Routing!.Result.Kind);Assert.Equal(EsDailyRouteKind.BlockedNoTrade,third[0].Routing!.Result.Kind);Assert.Empty(second[0].Decisions);Assert.Empty(third[0].Decisions);Assert.Empty(await reader.PageAsync(scope,["MorningBull"],3,1));
  var detail=await reader.DetailAsync(scope,selected.RuntimeSnapshotId);Assert.NotNull(detail);Assert.Single(detail.Decisions);Assert.Equal(selected.Decisions[0].Explanation,detail.Decisions[0].Explanation);Assert.Equal(error.Routing,await reader.RoutingDetailAsync(scope,error.Routing!.GroupId));Assert.Equal(blocked.Routing,await reader.RoutingDetailAsync(scope,blocked.Routing!.GroupId));
  await writer.AppendAsync(mixed,scope);Assert.Equal(counts,await reader.CountsAsync(scope));var changed=error with{Routing=error.Routing! with{Result=error.Routing!.Result with{Description="Conflicting rewritten explanation"}}};await Assert.ThrowsAsync<InvalidDataException>(()=>writer.AppendAsync([changed],scope));Assert.Equal(counts,await reader.CountsAsync(scope));
  var routeScope=scope with{EvaluationScopeId=Guid.NewGuid().ToString("D"),SourceEpoch=Guid.NewGuid()};var onlyError=Evaluation(EsDailyRouteKind.Error,routeScope,1);var onlyBlocked=Evaluation(EsDailyRouteKind.BlockedNoTrade,routeScope,2);var routeReceipt=await writer.AppendAsync([onlyError,onlyBlocked],routeScope);Assert.Equal(0,routeReceipt.Snapshots);Assert.Equal(0,routeReceipt.Decisions);Assert.Equal(0,routeReceipt.Finalized);Assert.Equal(2,routeReceipt.RoutingRecords);var routeCounts=await reader.CountsAsync(routeScope);Assert.Equal(0,routeCounts.Snapshots);Assert.Equal(0,routeCounts.Decisions);Assert.Equal(0,routeCounts.Finalized);Assert.Equal(2,routeCounts.SourceEvents);Assert.Equal(2,await reader.CountStrategiesAsync(routeScope,["MorningBull"]));Assert.All(await reader.PageAsync(routeScope,["MorningBull"],0,128),r=>{Assert.NotNull(r.Routing);Assert.Empty(r.Decisions);});
  var wrong=scope with{SourceEpoch=Guid.NewGuid()};await Assert.ThrowsAsync<InvalidDataException>(()=>reader.CountsAsync(wrong));
 }
 [Fact]public async Task Binary_saved_metadata_preserves_native_signal_graph_without_replaying_source_or_strategy()
 {
  var connection=Connection();var id=Guid.NewGuid();var epoch=Guid.NewGuid();var now=DateTimeOffset.UtcNow;var run=new BacktestingRunReceipt(id,1,1,Guid.NewGuid(),"Completed",new('a',64),"","","Isolated metadata roundtrip",now,now,true);var sourceSignal=new BacktestingResidentSourceSignal(0,1,1793802600000000000,7,"Bull",6000,"TrendDirectionChanged","UpTrend");var saved=new BacktestingResidentSavedResult(run,Guid.NewGuid(),1,["MorningBull"],"Completed",null,new(),new(Guid.NewGuid(),new(2026,11,4),new(2026,11,4),100000,new('a',64),new('b',64)),[],epoch,null,new("RouterPostgres",id.ToString("D"),"",epoch),null,null,null,null){SourceSignals=[sourceSignal]};var bytes=BacktestingResidentSavedResultCodec.Encode(saved);
  await using var db=new NpgsqlConnection(connection);await db.OpenAsync();await using(var schema=new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS router_test; CREATE TABLE IF NOT EXISTS router_test.saved_metadata(run_id uuid PRIMARY KEY,payload bytea NOT NULL)",db))await schema.ExecuteNonQueryAsync();await using(var insert=new NpgsqlCommand("INSERT INTO router_test.saved_metadata(run_id,payload) VALUES($1,$2)",db)){insert.Parameters.AddWithValue(id);insert.Parameters.AddWithValue(bytes);await insert.ExecuteNonQueryAsync();}await using var read=new NpgsqlCommand("SELECT payload FROM router_test.saved_metadata WHERE run_id=$1",db);read.Parameters.AddWithValue(id);var actual=(byte[])(await read.ExecuteScalarAsync())!;Assert.Equal(bytes,actual);var restored=BacktestingResidentSavedResultCodec.Decode(actual);Assert.Single(restored.SourceSignals);Assert.Equal(sourceSignal,restored.SourceSignals[0]);Assert.Equal(id,restored.Run.RunId);
 }

}
