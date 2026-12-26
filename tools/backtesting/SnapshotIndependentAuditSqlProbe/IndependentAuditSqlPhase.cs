using System.Text.Json;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using Ifm.SnapshotFinancialPostgres;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Framework.Storage;
using Microsoft.Extensions.Logging.Abstractions;
public sealed class IndependentAuditSqlPhase
{
 readonly FinancialEstablishedPostgres sql;readonly AttemptSupervisor owner;readonly string root;readonly EventSourceActorDbContext source;
 readonly TaskCompletionSource lifetime=new(TaskCreationOptions.RunContinuationsAsynchronously);FinancialPostgresWorkPermit? permit;
 IndependentAuditSqlPhase(FinancialEstablishedPostgres sql,AttemptSupervisor owner,string root,EventSourceActorDbContext source){this.sql=sql;this.owner=owner;this.root=root;this.source=source;}
 public static async Task<IndependentAuditSqlPhase> CreateAsync(FinancialEstablishedPostgres sql,PostgresEventTransaction raw,string dsn,AttemptSupervisor owner,string root,CancellationToken token)
 {
  var settings=new DbConnectionSettings().Add(EventSourceActorDbContext.EventSourceActorDbConnection,dsn,"System.Data.Postgres");
  var eventSchema=new EventSourceSchemaDb(settings,NullLogger<DbProvider>.Instance);var auditSchema=new EsDailySnapshotSchemaDb(settings,NullLogger<DbProvider>.Instance);
  var planned=eventSchema.ManagedTables.Concat(auditSchema.ManagedTables).Select(t=>t.Contains('.')?t:"public."+t).Append("public.ifm_established_db_canary").Distinct().Order().ToArray();WorkerV2Files.WriteImmutable(Path.Combine(root,"planned-audit-tables.json"),new{Tables=planned});
  await eventSchema.CreateAllAsync();await auditSchema.CreateAllAsync();
  var repos=new Dictionary<Type,object>();var factory=new DbContextFactory(new DbContextResolver(type=>repos[type]));var source=new EventSourceActorDbContext(settings,factory,NullLogger<DbProvider>.Instance);repos.Add(typeof(IObjectRepository<EventSourceActorDbContext>),source);AuditProbePoolEvidence.Write(Path.Combine(root,"actual-audit-pool-identities.json"),raw,source);return new(sql,owner,root,source);
 }
 public static async Task ReviewInputAsync(string output)
 {
  var repo=new DirectoryInfo(AppContext.BaseDirectory);while(repo is not null&&!Directory.Exists(Path.Combine(repo.FullName,"tools/backtesting/fixtures")))repo=repo.Parent;
  using var d=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(repo!.FullName,"tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.opening-group.json")));var snapshot=d.RootElement.GetProperty("snapshots")[0].Deserialize<EsDailyStrategySnapshot>(EsDailySnapshotJson.CreateOptions())!;
  var limits=new EsDailyCanonicalLimits(128,1048576,100000);AuditProbeReservation.RequireSingleFactCapacity(limits.MaxBytes,67108864);var serializedBytes=EsDailySnapshotWire.Serialize(snapshot,limits).Length;
  await using var sink=new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyBoundedAuditSink((e,ct)=>Task.FromResult(new EsDailyAuditAppendReceipt(true,null,null,true,true)),new(32,67108864,16,8388608,16,TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(8)),limits,TimeProvider.System);
  await sink.StartAsync(default);await sink.RecordSnapshotAsync(snapshot,default);await sink.DrainAsync(default);await sink.StopAsync(default);
  WorkerV2Files.WriteImmutable(output,new{Contract="F3.AuditInputOfflineReview.v1",SerializedSnapshotBytes=serializedBytes,DeclaredSnapshotBytes=limits.MaxBytes,AuditBudgetBytes=67108864,ActualHash=EsDailySnapshotWire.Hash(snapshot,limits),ExpectedHash=snapshot.SnapshotHash,Structure=EsDailyContractStructure.ValidateSnapshot(snapshot,limits),Status=AuditProbeDiagnostics.SafeStatus(sink.Status),SqlExecuted=false,ControlledAppendPort=true});
 }
 public async Task StartAsync(CancellationToken token){permit=await sql.RegisterOriginalWorkAsync(Guid.NewGuid(),lifetime.Task,WorkerEpochEffect.DispatchEstablished,token);}
 public async Task AppendAfterFrameReleasedAsync(CancellationToken token)
 {
  var repo=new DirectoryInfo(AppContext.BaseDirectory);while(repo is not null&&!Directory.Exists(Path.Combine(repo.FullName,"tools/backtesting/fixtures")))repo=repo.Parent;
  using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(repo!.FullName,"tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.opening-group.json")));
  var snapshot=doc.RootElement.GetProperty("snapshots")[0].Deserialize<EsDailyStrategySnapshot>(EsDailySnapshotJson.CreateOptions())!;
  var limits=new EsDailyCanonicalLimits(128,1048576,100000);AuditProbeReservation.RequireSingleFactCapacity(limits.MaxBytes,67108864);var serializedBytes=EsDailySnapshotWire.Serialize(snapshot,limits).Length;var delivery=new FinancialIndependentAuditDelivery(sql,source.DbReader,owner,limits);object[]? originalAppendFailure=null;var appender=new EsDailySnapshotAuditAppender(DiagnosticAuditSource.Wrap(source.DbWriter,error=>originalAppendFailure=AuditProbeDiagnostics.SafeExceptionChain(error)),delivery);
  EsDailyAuditAppendReceipt? observedReceipt=null;
  await using var sink=new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyBoundedAuditSink(async(e,ct)=>{var receipt=await sql.RunRegisteredWorkAsync(permit!,async inner=>delivery.ConfirmKnownProjection(e,await appender.TryAppendAsync(e,inner).ConfigureAwait(false)),ct);observedReceipt=receipt with{Explanation=AuditProbeDiagnostics.SafeMessage(receipt.Explanation)};return receipt;},new(32,67108864,16,8388608,16,TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(8)),limits,owner.PhysicalTime);
  try{await sink.StartAsync(token);await sink.RecordSnapshotAsync(snapshot,token);await sink.DrainAsync(token);await sink.StopAsync(token);
   var counts=await sql.RunRegisteredWorkAsync(permit!,ct=>sql.ExecuteReadOnlySnapshotAsync(async(tx,t)=>new[]{Convert.ToInt64(await tx.ScalarAsync("SELECT count(*) FROM trade.es_daily_strategy_signal_state",[],t)),Convert.ToInt64(await tx.ScalarAsync("SELECT count(*) FROM trade.es_daily_strategy_operator_decision",[],t)),Convert.ToInt64(await tx.ScalarAsync("SELECT count(*) FROM trade.es_daily_strategy_selection_group",[],t))},ct),token);
   var observedHash=await sql.RunRegisteredWorkAsync(permit!,ct=>sql.ExecuteReadOnlySnapshotAsync(async(tx,t)=>Convert.ToString(await tx.ScalarAsync("SELECT snapshot_hash FROM trade.es_daily_strategy_signal_state",[],t)),ct),token);
   var originalEvents=await sql.RunRegisteredWorkAsync(permit!,ct=>sql.ExecuteReadOnlySnapshotAsync(async(tx,t)=>Convert.ToInt64(await tx.ScalarAsync("SELECT count(*) FROM public.event_log",[],t)),ct),token);
   WorkerV2Files.WriteImmutable(Path.Combine(root,"actual-independent-audit-sql-observation.json"),new{Contract="F3.ActualIndependentAuditSqlObservation.v1",SerializedSnapshotBytes=serializedBytes,DeclaredSnapshotBytes=limits.MaxBytes,AuditBudgetBytes=67108864,Counts=counts,ExpectedSnapshotHash=snapshot.SnapshotHash,ObservedSnapshotHash=observedHash,OriginalSourceEvents=originalEvents,SinkStatus=AuditProbeDiagnostics.SafeStatus(sink.Status),AppendReceipt=observedReceipt,ActualProjectionCompletion=delivery.LastCompletion,OriginalAppendFailure=originalAppendFailure,ActualFinancialFrameReleased=true,StrategyEvaluated=false,FinancialOrdersSubmitted=false});
   if(observedHash!=snapshot.SnapshotHash||originalEvents!=1)throw new InvalidDataException("AUDIT.SQL.ORIGINAL_SOURCE_AND_SNAPSHOT_HASH_REQUIRED");
   if(sink.Status.Committed!=1||sink.Status.AppendUnconfirmed!=0||sink.Status.DeliveryUnconfirmed!=0||delivery.LastCompletion is null)throw new InvalidDataException("AUDIT.SQL.ACTUAL_AFFIRMATIVE_COMPLETION_REQUIRED");
   if(counts[0]!=1||counts[1]!=0||counts[2]!=0)throw new InvalidDataException("AUDIT.SQL.ACTUAL_INITIAL_ONLY_PROJECTION_REQUIRED");
   WorkerV2Files.WriteImmutable(Path.Combine(root,"actual-independent-audit-sql.json"),new{Contract="F3.ActualIndependentAuditSql.v1",Counts=counts,OriginalSourceEvents=originalEvents,ObservedSnapshotHash=observedHash,SnapshotId=snapshot.Identity.SnapshotId,SnapshotHash=snapshot.SnapshotHash,Status=AuditProbeDiagnostics.SafeStatus(sink.Status),ActualProjectionCompletion=delivery.LastCompletion,FinancialFrameAlreadyReleased=true,StrategyEvaluated=false,FinancialOrdersSubmitted=false});
  }finally{lifetime.TrySetResult();if((object)source is IAsyncDisposable a)await a.DisposeAsync();else if((object)source is IDisposable d)d.Dispose();}
 }
}
