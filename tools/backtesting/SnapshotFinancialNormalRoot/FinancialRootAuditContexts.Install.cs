using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Aliases the normal SI-backed context's existing capabilities; creates no database or writer.</summary>
public static partial class FinancialRootAuditContexts
{
 public static void Install(IServiceCollection services)
 {
  services.RemoveAll<IEventSourceActorDbReadContext>();services.RemoveAll<IEventSourceActorDbWriteContext>();
  services.AddSingleton<IEventSourceActorDbReadContext>(p=>p.GetRequiredService<IEventSourceActorDbContext>().DbReader);
  services.AddSingleton<IEventSourceActorDbWriteContext>(p=>p.GetRequiredService<IEventSourceActorDbContext>().DbWriter);
 }
}
