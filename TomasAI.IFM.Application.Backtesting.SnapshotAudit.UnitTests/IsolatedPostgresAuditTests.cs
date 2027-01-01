using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;

public sealed class IsolatedAuditPostgresFactAttribute:FactAttribute
{
 public IsolatedAuditPostgresFactAttribute(){if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_SNAPSHOT_AUDIT_TEST_CONNECTION")))Skip="Explicit isolated audit PostgreSQL connection was not supplied.";}
}

/// <summary>Real SQL projection tests only. Source payloads are synthetic; no strategy, order, broker or financial action runs.</summary>
public sealed partial class IsolatedPostgresAuditTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 static async Task<NpgsqlConnection> Open()
 {
  var value=Environment.GetEnvironmentVariable("IFM_SNAPSHOT_AUDIT_TEST_CONNECTION");
  if(string.IsNullOrWhiteSpace(value))throw new InvalidOperationException("Explicit isolated audit connection is required.");
  var settings=new NpgsqlConnectionStringBuilder(value);
  if(settings.Host is not ("localhost" or "127.0.0.1" or "::1")||settings.Database?.StartsWith("ifm_sp08_",StringComparison.Ordinal)!=true)
   throw new InvalidOperationException("Audit tests require localhost and an explicitly owned ifm_sp08_ database.");
  settings.IncludeErrorDetail=false;
  var connection=new NpgsqlConnection(settings.ConnectionString);
  await connection.OpenAsync();
  await using var check=new NpgsqlCommand("SELECT current_database()",connection);
  if((string?)await check.ExecuteScalarAsync()!=settings.Database){await connection.DisposeAsync();throw new InvalidOperationException("Audit database ownership verification failed.");}
  return connection;
 }
 static string Schema()=>"audit_it_"+Guid.NewGuid().ToString("N");
 static async Task Create(NpgsqlConnection connection,string schema)
 {await using var command=new NpgsqlCommand(EsDailySnapshotSchema.Create(schema),connection){CommandTimeout=30};await command.ExecuteNonQueryAsync();}
 static EsDailyAuditEvent Event(object payload,Guid id,string stream)=>EsDailyAuditEventFactory.Create(payload,id,Guid.NewGuid(),stream,"SyntheticProjectionContractFixture",DateTime.UtcNow,Limits);
 static (EsDailyStrategySnapshot Snapshot,EsDailyAuditEvent[] Events) SyntheticSource()
 {
  var snapshot=EsDailySnapshotCapture.Capture(new("SyntheticControlled.PrivatePostgres","ProjectionOnly",Guid.NewGuid()),null,Limits)[0];
  var stream=EsDailyAuditEventFactory.StreamForGroup(snapshot.Identity.GroupId);
  var events=new List<EsDailyAuditEvent>();var id=Guid.NewGuid();
  events.Add(Event(new EsDailyStrategySignalDecisionRecorded(new("EsDailyStrategySignalDecisionRecorded"),id.ToString("D"),snapshot,"SyntheticProjectionOnly_NoStrategyExecuted",Enum.GetValues<EsDailyOperator>().ToImmutableArray(),null),id,stream));
  var references=ImmutableArray.CreateBuilder<EsDailyResultReference>();
  foreach(var stage in Enum.GetValues<EsDailyOperator>()){
   var result=new EsDailyOperatorResult{DecisionId=Guid.NewGuid().ToString("D"),Identity=snapshot.Identity,SnapshotHash=snapshot.SnapshotHash!,Operator=stage,ExecutionStatus=EsDailyExecutionStatus.NotExecuted,BusinessDecision=EsDailyBusinessDecision.NoDecision,RecordingIdentity=EsDailyRecordingIdentity.Controller,EvaluatorVersion="SyntheticProjectionFixture.v1",ReasonCode="TEST.ACTOR_NOT_EXECUTED",Explanation="Synthetic controller evidence: no strategy actor was invoked."};
   references.Add(new(result.DecisionId,EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(result,Json)),Limits),stage));
   id=Guid.NewGuid();events.Add(Event(new EsDailyStrategyPipelineDecisionRecorded(new("EsDailyStrategyPipelineDecisionRecorded"),id.ToString("D"),snapshot,result,null),id,stream));
  }
  var group=new EsDailySelectionGroupEvidence{GroupId=snapshot.Identity.GroupId,ContentHash="",Namespace=snapshot.Identity.Namespace,EvaluationScopeId=snapshot.Identity.EvaluationScopeId,OriginalTriggerId=snapshot.Identity.OriginalTriggerId,OutcomeCode="TEST.NO_STRATEGY_EXECUTED",Unknown=Enum.GetValues<EsDailyStrategyCode>().ToImmutableArray()};
  var raw=JsonSerializer.SerializeToElement(group,Json);var hashed=raw.EnumerateObject().Where(p=>p.Name!="contentHash").ToDictionary(p=>p.Name,p=>p.Value.Clone());
  group=group with{ContentHash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(hashed)),Limits)};
  id=Guid.NewGuid();events.Add(Event(new EsDailyStrategySelectionGroupResolved(new("EsDailyStrategySelectionGroupResolved"),id.ToString("D"),group,null),id,stream));
  var aggregate=new EsDailyAggregateDimensions("Unknown","Undetermined","Unavailable","Complete","None","NotDispatchedByProfile","Synthetic projection fixture; no strategy or financial action executed.",true,[new(EsDailyExecutionStatus.NotExecuted,5)]);
  id=Guid.NewGuid();events.Add(Event(new EsDailyStrategyEvaluationFinalized(new("EsDailyStrategyEvaluationFinalized"),id.ToString("D"),snapshot.Identity,snapshot.SnapshotHash!,references.ToImmutable(),aggregate,[],null),id,stream));
  return(snapshot,events.ToArray());
 }
 static async Task Apply(NpgsqlConnection connection,string schema,IReadOnlyList<EsDailyAuditEvent> events,bool commit=true)
 {
  await using var transaction=await connection.BeginTransactionAsync();var enlisted=new Enlisted(connection,transaction);var projection=new EsDailySnapshotProjection(schema,Limits);
  for(var index=0;index<events.Count;index++)Assert.True(await projection.ApplyAsync(enlisted,events[index],index+1));
  if(commit)await transaction.CommitAsync();else await transaction.RollbackAsync();
 }
 static async Task<long> Count(NpgsqlConnection connection,string schema,string table)
 {await using var command=new NpgsqlCommand($"SELECT count(*) FROM {EsDailySnapshotSchema.Name(schema)}.{table}",connection);return Convert.ToInt64(await command.ExecuteScalarAsync(),System.Globalization.CultureInfo.InvariantCulture);}

 [IsolatedAuditPostgresFact] public async Task ActualDdlAllThreeBusinessTablesAndReadOnlyRebuildParity()
 {
  await using var connection=await Open();var original=Schema();var replacement=Schema();await Create(connection,original);await Create(connection,replacement);var source=SyntheticSource();
  await Apply(connection,original,source.Events);await Apply(connection,replacement,source.Events);
  Assert.Equal(1,await Count(connection,original,"es_daily_strategy_signal_state"));Assert.Equal(5,await Count(connection,original,"es_daily_strategy_operator_decision"));Assert.Equal(1,await Count(connection,original,"es_daily_strategy_selection_group"));
  await using var transaction=await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);await using(var command=new NpgsqlCommand("SET TRANSACTION READ ONLY",connection,transaction))await command.ExecuteNonQueryAsync();
  var enlisted=new Enlisted(connection,transaction);var first=await EsDailyProjectionComparison.ObserveAsync(enlisted,original);var second=await EsDailyProjectionComparison.ObserveAsync(enlisted,replacement);var comparison=EsDailyProjectionComparison.Compare(first,second);
  Assert.True(comparison.Equivalent);Assert.True(comparison.Complete);await transaction.CommitAsync();
 }
 [IsolatedAuditPostgresFact] public async Task DuplicateAndConflictingCommittedIdentitiesCannotOverwriteRows()
 {
  await using var connection=await Open();var schema=Schema();await Create(connection,schema);var source=SyntheticSource();await Apply(connection,schema,source.Events);
  await using(var transaction=await connection.BeginTransactionAsync()){
   Assert.True(await new EsDailySnapshotProjection(schema,Limits).ApplyAsync(new Enlisted(connection,transaction),source.Events[0],1));await transaction.CommitAsync();
  }
  Assert.Equal(source.Events.Length,await Count(connection,schema,"es_daily_strategy_projection_event"));
  var id=source.Events[0].Id;var conflicting=Event(new EsDailyStrategySignalDecisionRecorded(new("EsDailyStrategySignalDecisionRecorded"),id.ToString("D"),source.Snapshot,"Conflicting payload",Enum.GetValues<EsDailyOperator>().ToImmutableArray(),null),id,source.Events[0].AggregateId);
  await using(var transaction=await connection.BeginTransactionAsync()){
   await Assert.ThrowsAsync<InvalidDataException>(()=>new EsDailySnapshotProjection(schema,Limits).ApplyAsync(new Enlisted(connection,transaction),conflicting,1));await transaction.RollbackAsync();
  }
  Assert.Equal(source.Events.Length,await Count(connection,schema,"es_daily_strategy_projection_event"));
 }
 [IsolatedAuditPostgresFact] public async Task RollbackAndGapLeaveNoPartialBusinessRowsOrCheckpoint()
 {
  await using var connection=await Open();var schema=Schema();await Create(connection,schema);var source=SyntheticSource();await Apply(connection,schema,source.Events,commit:false);
  foreach(var table in new[]{"es_daily_strategy_signal_state","es_daily_strategy_operator_decision","es_daily_strategy_selection_group","es_daily_strategy_projection_source","es_daily_strategy_projection_event"})Assert.Equal(0,await Count(connection,schema,table));
  await using var transaction=await connection.BeginTransactionAsync();var error=await Assert.ThrowsAsync<EsDailyProjectionGapException>(()=>new EsDailySnapshotProjection(schema,Limits).ApplyAsync(new Enlisted(connection,transaction),source.Events[0],2));Assert.Equal(1,error.Expected);await transaction.RollbackAsync();
  Assert.Equal(0,await Count(connection,schema,"es_daily_strategy_projection_event"));
 }
 [IsolatedAuditPostgresFact] public async Task DifferentEventCannotOverwriteAnExistingCanonicalSnapshotOrOperator()
 {
  await using var connection=await Open();var schema=Schema();await Create(connection,schema);var source=SyntheticSource();await Apply(connection,schema,source.Events);
  var changed=source.Snapshot with{Configuration=EsDailyField<EsDailyResolvedConfiguration>.Present(new(){Enabled=EsDailyField<EsDailyFlag>.Present(new(false))}),SnapshotHash=null};
  changed=EsDailySnapshotWire.Deserialize(EsDailySnapshotWire.Serialize(changed,Limits),Limits);
  var id=Guid.NewGuid();var conflict=Event(new EsDailyStrategySignalDecisionRecorded(new("EsDailyStrategySignalDecisionRecorded"),id.ToString("D"),changed,"Synthetic conflicting snapshot",Enum.GetValues<EsDailyOperator>().ToImmutableArray(),null),id,source.Events[0].AggregateId);
  await using(var transaction=await connection.BeginTransactionAsync()){
   await Assert.ThrowsAsync<InvalidDataException>(()=>new EsDailySnapshotProjection(schema,Limits).ApplyAsync(new Enlisted(connection,transaction),conflict,source.Events.Length+1));await transaction.RollbackAsync();
  }
  using var payload=source.Events[1].ReadPayload(Limits);var recorded=JsonSerializer.Deserialize<EsDailyStrategyPipelineDecisionRecorded>(payload.RootElement,Json)!;
  var result=recorded.Result with{DecisionId=Guid.NewGuid().ToString("D"),Explanation="Synthetic different canonical operator content."};
  id=Guid.NewGuid();conflict=Event(recorded with{EventId=id.ToString("D"),Result=result},id,source.Events[0].AggregateId);
  await using(var transaction=await connection.BeginTransactionAsync()){
   await Assert.ThrowsAsync<InvalidDataException>(()=>new EsDailySnapshotProjection(schema,Limits).ApplyAsync(new Enlisted(connection,transaction),conflict,source.Events.Length+1));await transaction.RollbackAsync();
  }
  Assert.Equal(source.Events.Length,await Count(connection,schema,"es_daily_strategy_projection_event"));
  Assert.Equal(1,await Count(connection,schema,"es_daily_strategy_signal_state"));Assert.Equal(5,await Count(connection,schema,"es_daily_strategy_operator_decision"));
  await using var check=new NpgsqlCommand($"SELECT snapshot_hash FROM {schema}.es_daily_strategy_signal_state",connection);Assert.Equal(source.Snapshot.SnapshotHash,(string?)await check.ExecuteScalarAsync());
 }
 [IsolatedAuditPostgresFact] public async Task UnknownCommittedSchemaRetainsExactRawBytesWithoutCheckpointAdvance()
 {
  await using var connection=await Open();var schema=Schema();await Create(connection,schema);var id=Guid.NewGuid();var source=Event(new EsDailyStrategyEvaluationIncidentRecorded(new("EsDailyStrategyEvaluationIncidentRecorded",Minor:1),id.ToString("D"),null,"SyntheticUnsupportedVersion","Projection compatibility fixture only",null,new EsDailyCanonicalValue.Null(),null),id,EsDailyAuditEventFactory.StreamForGroup("synthetic-unknown-schema"));
  await using(var transaction=await connection.BeginTransactionAsync()){
   Assert.False(await new EsDailySnapshotProjection(schema,Limits).ApplyAsync(new Enlisted(connection,transaction),source,1));await transaction.CommitAsync();
  }
  await using var command=new NpgsqlCommand($"SELECT payload_utf8,projection_state FROM {schema}.es_daily_strategy_projection_event WHERE event_identity=$1",connection);command.Parameters.AddWithValue(source.Id);await using var reader=await command.ExecuteReaderAsync();Assert.True(await reader.ReadAsync());Assert.Equal(source.PayloadUtf8.ToArray(),reader.GetFieldValue<byte[]>(0));Assert.Equal("Incompatible",reader.GetString(1));await reader.CloseAsync();
  Assert.Equal(0,await Count(connection,schema,"es_daily_strategy_projection_source"));Assert.Equal(0,await Count(connection,schema,"es_daily_strategy_signal_state"));
 }
 sealed class Enlisted(NpgsqlConnection connection,NpgsqlTransaction transaction):IEnlistedPostgresTransaction
 {
  NpgsqlCommand Command(string sql,object?[] values,PostgresQueryTimeout? timeout)
  {
   var command=new NpgsqlCommand(sql,connection,transaction){CommandTimeout=timeout is null?30:Math.Max(1,(int)Math.Ceiling(timeout.StatementTimeout.TotalSeconds))};
   foreach(var value in values){var type=value switch{null=>NpgsqlDbType.Unknown,string=>NpgsqlDbType.Text,byte[]=>NpgsqlDbType.Bytea,Guid=>NpgsqlDbType.Uuid,long=>NpgsqlDbType.Bigint,int=>NpgsqlDbType.Integer,bool=>NpgsqlDbType.Boolean,string[]=>NpgsqlDbType.Array|NpgsqlDbType.Text,_=>throw new NotSupportedException("Unexpected synthetic audit SQL parameter type.")};command.Parameters.Add(new NpgsqlParameter{NpgsqlDbType=type,Value=value??DBNull.Value});}return command;
  }
  public async Task<int> ExecuteAsync(string sql,object?[] values,CancellationToken token,PostgresQueryTimeout? timeout=null){await using var command=Command(sql,values,timeout);return await command.ExecuteNonQueryAsync(token);}
  public async Task<object?> ScalarAsync(string sql,object?[] values,CancellationToken token,PostgresQueryTimeout? timeout=null){await using var command=Command(sql,values,timeout);var value=await command.ExecuteScalarAsync(token);return value is DBNull?null:value;}
  public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql,object?[] values,Func<DbDataReader,T> map,CancellationToken token,PostgresQueryTimeout? timeout=null){await using var command=Command(sql,values,timeout);await using var reader=await command.ExecuteReaderAsync(token);var rows=new List<T>();while(await reader.ReadAsync(token))rows.Add(map(reader));return rows;}
 }
}
