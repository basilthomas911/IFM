using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SimpleInjector;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialNormalRoot;

/// <summary>Preserves the actual activation failure and requested closed actor identity.
/// Unlike the general resolver, financial startup cannot turn a failed activation into null.</summary>
internal sealed class FinancialRootActorFactory(Func<Type,object> resolve,Type[] family):IActorFactory
{
 readonly HashSet<Type> allowed=family.ToHashSet();
 public IActor GetActor(Type actorType)
 {
  if(!allowed.Contains(actorType))throw new InvalidOperationException("FINANCIAL.ROOT.ACTOR_OUTSIDE_ORIGINAL_FAMILY:"+actorType.FullName);
  try{return resolve(actorType) as IActor??throw new InvalidOperationException("Resolved value does not implement IActor");}
  catch(Exception error){throw new InvalidOperationException("FINANCIAL.ROOT.ACTOR_ACTIVATION_FAILED:"+actorType.FullName,error);}
 }
 public IActor CreateRealtimeReplacement(Type actorType)=>throw new InvalidOperationException("FINANCIAL.ROOT.REALTIME_ACTOR_REPLACEMENT_FORBIDDEN:"+actorType.FullName);
 internal static void Install(IServiceCollection services,Container injector,FinancialRootActorRegistry registry)
 {
  services.RemoveAll<IActorFactory>();
  services.AddSingleton<IActorFactory>(new FinancialRootActorFactory(injector.GetInstance,registry.ActorTypes));
 }
}
