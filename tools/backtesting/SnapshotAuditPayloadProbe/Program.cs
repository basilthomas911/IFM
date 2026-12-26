using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
if(args.Length!=2)throw new ArgumentException("Pinned case.json, new output.json");
if(File.Exists(args[1]))throw new IOException("New output required");
using var document=JsonDocument.Parse(File.ReadAllBytes(args[0]));
var limits=new EsDailyCanonicalLimits(128,1_048_576,100_000);var options=EsDailySnapshotJson.CreateOptions();
var snapshots=document.RootElement.GetProperty("snapshots").EnumerateArray().Select(s=>JsonSerializer.Deserialize<EsDailyStrategySnapshot>(s,options)!).OrderByDescending(s=>JsonSerializer.SerializeToUtf8Bytes(s,options).Length).ToArray();
var rows=new List<object>();
for(var index=0;index<12;index++){
 var snapshot=snapshots[index%snapshots.Length];var id=Guid.NewGuid();var timer=Stopwatch.StartNew();var allocation=GC.GetTotalAllocatedBytes();
 var payload=new EsDailyStrategySignalDecisionRecorded(new("EsDailyStrategySignalDecisionRecorded"),id.ToString("D"),snapshot,"EvaluationRequested",[EsDailyOperator.RegimeDiscovery,EsDailyOperator.MarketCondition,EsDailyOperator.TradeSelection,EsDailyOperator.OrderComposition,EsDailyOperator.RiskManagement],null);
 var audit=EsDailyAuditEventFactory.Create(payload,id,Guid.NewGuid(),EsDailyAuditEventFactory.StreamForGroup(snapshot.Identity.GroupId),snapshot.Identity.EvaluationId,DateTime.UtcNow,limits);var create=timer.Elapsed.TotalMilliseconds;
 var binary=EventLogMessagePackCodec.Shared.Serialize(audit);var encode=timer.Elapsed.TotalMilliseconds-create;
 var copy=EventLogMessagePackCodec.Shared.Deserialize<EsDailyStrategySignalDecisionRecordedEvent>(1,binary);var decode=timer.Elapsed.TotalMilliseconds-create-encode;
 var tx=new Transaction();await new EsDailySnapshotProjection("trade",limits).ApplyAsync(tx,copy,1);var projection=timer.Elapsed.TotalMilliseconds-create-encode-decode;
 rows.Add(new{Index=index,SnapshotHash=snapshot.SnapshotHash,SnapshotBytes=JsonSerializer.SerializeToUtf8Bytes(snapshot,options).Length,EventPayloadBytes=audit.PayloadUtf8.Length,BinaryBytes=binary.Length,FactoryMilliseconds=create,EventLogEncodeMilliseconds=encode,EventLogDecodeMilliseconds=decode,ProjectionCpuMilliseconds=projection,TotalMilliseconds=timer.Elapsed.TotalMilliseconds,AllocatedBytes=GC.GetTotalAllocatedBytes()-allocation,tx.Statements,SqlRoundTripMilliseconds=(double?)null,SqlScope="NotExecuted_ImmediateInMemoryTransactionOnly"});
}
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);File.WriteAllText(args[1],JsonSerializer.Serialize(new{Contract="IFM.SP18.AuditLargestH2PayloadCpu.v1",Rows=rows,DatabaseAccessed=false,StrategyWorkflowInvoked=false,NoSqlLatencyInference=true},new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(args[1]);
sealed class Transaction:IEnlistedPostgresTransaction{
 public int Statements;
 public Task<int> ExecuteAsync(string sql,object?[] values,CancellationToken token,PostgresQueryTimeout? timeout=null){Statements++;token.ThrowIfCancellationRequested();return Task.FromResult(1);}
 public Task<object?> ScalarAsync(string sql,object?[] values,CancellationToken token,PostgresQueryTimeout? timeout=null){Statements++;token.ThrowIfCancellationRequested();return Task.FromResult<object?>(sql.StartsWith("SELECT revision",StringComparison.Ordinal)?null:1);}
 public Task<IReadOnlyList<T>> QueryAsync<T>(string sql,object?[] values,Func<DbDataReader,T> map,CancellationToken token,PostgresQueryTimeout? timeout=null){Statements++;token.ThrowIfCancellationRequested();return Task.FromResult<IReadOnlyList<T>>([]);}
}
