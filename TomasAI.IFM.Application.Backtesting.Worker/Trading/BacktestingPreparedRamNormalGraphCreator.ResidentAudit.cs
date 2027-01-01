using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 sealed record ResidentAudit(EsDailyBoundedAuditSink Sink,IndependentAuditStorage Storage,BacktestingRamIndependentAuditDelivery Delivery);
 sealed class ResidentAuditPort(ResidentApplication app):IEsDailySnapshotDecisionSink
 {
  EsDailyBoundedAuditSink Sink=>app.Current.Audit?.Sink??throw new InvalidOperationException("BACKTEST.RESIDENT.RUN_AUDIT_NOT_BOUND");
  public ValueTask RecordSnapshotAsync(EsDailyStrategySnapshot snapshot,CancellationToken token)=>Sink.RecordSnapshotAsync(snapshot,token);
  public ValueTask RecordAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult decision,CancellationToken token)=>Sink.RecordAsync(snapshot,decision,token);
 }
 static void ConfigureResidentAudit(WebApplicationBuilder builder,ResidentApplication app)
 {
  builder.Services.RemoveAll<IEsDailySnapshotDecisionSink>();
  builder.Services.AddSingleton<IEsDailySnapshotDecisionSink>(new ResidentAuditPort(app));
 }
 ResidentAudit CreateResidentAudit(Allocation state)
 {
  var settings=state.Get<IDbConnectionSettings>();
  var storage=new IndependentAuditStorage(new EventSourceActorDbContext(settings,state.Get<IDbContextFactory>(),
   state.Get<ILogger<DbProvider>>(),timeProvider:TimeProvider.System),new PostgresEventTransaction(settings,timeProvider:TimeProvider.System));
  var limits=state.Get<EsDailyCanonicalLimits>();
  var delivery=new BacktestingRamIndependentAuditDelivery(storage.Transactions,storage.Source.DbReader,limits);
  var appender=new EsDailySnapshotAuditAppender(storage.Source.DbWriter,delivery);
  var config=state.Configuration!;var section="AppSettings:EsDailySnapshot:Audit:";
  int Int(string key)=>int.Parse(config[section+key]!,System.Globalization.CultureInfo.InvariantCulture);
  long Long(string key)=>long.Parse(config[section+key]!,System.Globalization.CultureInfo.InvariantCulture);
  TimeSpan Milliseconds(string key)=>TimeSpan.FromMilliseconds(double.Parse(config[section+key]!,System.Globalization.CultureInfo.InvariantCulture));
  var options=new EsDailyAuditSinkOptions(Int("MaximumItems"),Long("MaximumBytes"),Int("MaximumEvaluations"),Long("MaximumTrackingBytes"),
   Int("MaximumDiagnostics"),Milliseconds("AppendTimeoutMilliseconds"),Milliseconds("AppendJoinTimeoutMilliseconds"),Milliseconds("ShutdownTimeoutMilliseconds"));
  options.Validate();
  var sink=new EsDailyBoundedAuditSink(async(source,token)=>
  {
   using var context=state.EnterRunContext();
   return delivery.ConfirmKnownProjection(source,await appender.TryAppendAsync(source,token).ConfigureAwait(false));
  },options,limits){IndependentPersistence=true};
  var binary=new EsDailyBinaryAuditWriter(storage.Transactions);
  sink.BindBinaryRuntimeAppend(async(evaluations,token)=>
  {
   using var context=state.EnterRunContext();
   var scope=EsDailyBinaryAuditWriter.ScopeOf(evaluations[0],state.Run.Generation);
   if(scope.SourceEpoch!=state.SourceEpoch)throw new InvalidDataException("Resident binary audit source epoch conflict.");
   return await binary.AppendAsync(evaluations,scope,token).ConfigureAwait(false);
  });
  return new(sink,storage,delivery);
 }
}
