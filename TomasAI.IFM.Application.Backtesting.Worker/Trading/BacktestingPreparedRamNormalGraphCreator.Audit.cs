using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Framework.Storage;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 sealed record IndependentAuditStorage(EventSourceActorDbContext Source,IPostgresEventTransaction Transactions);
 static void ConfigureAudit(WebApplicationBuilder builder)
 {
  var section=builder.Configuration.GetSection("AppSettings:EsDailySnapshot:Audit");
  string[] keys=["MaximumItems","MaximumBytes","MaximumEvaluations","MaximumTrackingBytes","MaximumDiagnostics","AppendTimeoutMilliseconds","AppendJoinTimeoutMilliseconds","ShutdownTimeoutMilliseconds"];
  if(keys.Any(key=>section[key] is null))throw new InvalidDataException("BACKTEST.RAM.EXPLICIT_QUALIFIED_AUDIT_LIMITS_REQUIRED");
  var options=new EsDailyAuditSinkOptions(section.GetValue<int>("MaximumItems"),section.GetValue<long>("MaximumBytes"),section.GetValue<int>("MaximumEvaluations"),
   section.GetValue<long>("MaximumTrackingBytes"),section.GetValue<int>("MaximumDiagnostics"),TimeSpan.FromMilliseconds(section.GetValue<double>("AppendTimeoutMilliseconds")),
   TimeSpan.FromMilliseconds(section.GetValue<double>("AppendJoinTimeoutMilliseconds")),TimeSpan.FromMilliseconds(section.GetValue<double>("ShutdownTimeoutMilliseconds")));options.Validate();
  var services=builder.Services;
  // Audit has physical recording time and no replay-frame dependency. Financial contexts are unchanged.
  services.AddSingleton<IndependentAuditStorage>(p=>{
   var settings=p.GetRequiredService<IDbConnectionSettings>();
   return new(new EventSourceActorDbContext(settings,p.GetRequiredService<IDbContextFactory>(),
    p.GetRequiredService<ILogger<DbProvider>>(),timeProvider:TimeProvider.System),
    new PostgresEventTransaction(settings,timeProvider:TimeProvider.System));
  });
  services.RemoveAll<IEsDailyCommittedAuditDelivery>();
  services.AddSingleton<BacktestingRamIndependentAuditDelivery>(provider=>new(provider.GetRequiredService<IndependentAuditStorage>().Transactions,
   provider.GetRequiredService<IndependentAuditStorage>().Source.DbReader,provider.GetRequiredService<EsDailyCanonicalLimits>()));
  services.AddSingleton<IEsDailyCommittedAuditDelivery>(provider=>provider.GetRequiredService<BacktestingRamIndependentAuditDelivery>());
  services.RemoveAll<EsDailySnapshotAuditAppender>();
  services.AddSingleton(provider=>new EsDailySnapshotAuditAppender(provider.GetRequiredService<IndependentAuditStorage>().Source.DbWriter,provider.GetRequiredService<BacktestingRamIndependentAuditDelivery>()));
  services.RemoveAll<IEsDailySnapshotDecisionSink>();
  services.AddSingleton<IEsDailySnapshotDecisionSink>(provider=>{
   var appender=provider.GetRequiredService<EsDailySnapshotAuditAppender>();var delivery=provider.GetRequiredService<BacktestingRamIndependentAuditDelivery>();
   var sink=new EsDailyBoundedAuditSink(async(source,token)=>delivery.ConfirmKnownProjection(source,await appender.TryAppendAsync(source,token).ConfigureAwait(false)),options,provider.GetRequiredService<EsDailyCanonicalLimits>()){IndependentPersistence=true};
   var binary=new EsDailyBinaryAuditWriter(provider.GetRequiredService<IndependentAuditStorage>().Transactions);
   sink.BindBinaryRuntimeAppend((evaluations,token)=>{
    return binary.AppendAsync(evaluations,EsDailyBinaryAuditWriter.ScopeOf(evaluations[0]),token);
   });
   return sink;
  });
 }
 static Task StartIndependentAuditAsync(EsDailyBoundedAuditSink sink,CancellationToken token)
 {
  // Never capture the source's AsyncLocal replay work/frame in the independent audit worker.
  if(ExecutionContext.IsFlowSuppressed())return sink.StartAsync(token);
  using var suppressed=ExecutionContext.SuppressFlow();return sink.StartAsync(token);
 }
}
