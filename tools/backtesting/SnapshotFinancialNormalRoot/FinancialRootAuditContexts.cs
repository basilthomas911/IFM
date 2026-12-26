using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Aliases the normal SI-backed context's existing capabilities; creates no database or writer.</summary>
public static class FinancialRootAuditContexts
{
 public static void Install(IServiceCollection services)
 {
  services.RemoveAll<IEventSourceActorDbReadContext>();services.RemoveAll<IEventSourceActorDbWriteContext>();
  services.AddSingleton<IEventSourceActorDbReadContext>(p=>p.GetRequiredService<IEventSourceActorDbContext>().DbReader);
  services.AddSingleton<IEventSourceActorDbWriteContext>(p=>p.GetRequiredService<IEventSourceActorDbContext>().DbWriter);
 }
 public static (TomasAI.IFM.Application.Storage.EsDailySnapshot.EsDailySnapshotAuditAppender Appender,FinancialIndependentAuditDelivery Delivery) CreateAppender(IServiceProvider provider,IPostgresEventTransaction transactions,TomasAI.IFM.Application.Backtesting.CaseSupervision.AttemptSupervisor owner,TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyCanonicalLimits limits,TimeProvider clock)
 {
  RequireOriginalContexts(provider,clock);var delivery=new FinancialIndependentAuditDelivery(transactions,provider.GetRequiredService<IEventSourceActorDbReadContext>(),owner,limits);return(new(provider.GetRequiredService<IEventSourceActorDbWriteContext>(),delivery),delivery);
 }
 public static void RequireOriginalContexts(IServiceProvider provider,TimeProvider clock)
 {
  var actual=provider.GetRequiredService<IEventSourceActorDbContext>();
  if(!ReferenceEquals(actual.DbReader,provider.GetRequiredService<IEventSourceActorDbReadContext>())||!ReferenceEquals(actual.DbWriter,provider.GetRequiredService<IEventSourceActorDbWriteContext>())||!ReferenceEquals(actual.BusinessClock,clock))throw new InvalidOperationException("FINANCIAL.AUDIT.ORIGINAL_CONTEXT_AND_CLOCK_REQUIRED");
 }
}
