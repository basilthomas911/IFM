using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SimpleInjector;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Query;
namespace Ifm.SnapshotPresentationStreamNormalRoot;
public sealed class PresentationStreamQueryActorRegistry:IActorRegistry
{
 public Type[] ActorTypes=>[typeof(IActor<EsDailySnapshotQueryActor>),typeof(IActor<TomasAI.IFM.Domain.MarketData.Query.Actor.MarketDataQueryActor>),typeof(IActor<TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Query.Actor.FuturesContractQueryActor>),typeof(IActor<TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Query.Actor.FuturesItiSignalQueryActor>)];
 public void RequireExact(IActorRegistry actual){if(!ReferenceEquals(actual,this)||!actual.ActorTypes.SequenceEqual(ActorTypes))throw new InvalidOperationException("PRESENTATION.ROOT.EXACT_QUERY_ACTOR_REQUIRED");}
}
public static class PresentationStreamQueryRestrictions
{
 public static bool Forbidden(Type t)
 {
  var n=t.FullName??t.Name;
  return n.StartsWith("TomasAI.IFM.Application.TradeBroker.",StringComparison.Ordinal)||n.StartsWith("TomasAI.IFM.Framework.TradeBroker.",StringComparison.Ordinal)||n.StartsWith("TomasAI.IFM.Domain.Portfolio.Execution.",StringComparison.Ordinal)||n.StartsWith("TomasAI.IFM.Domain.Portfolio.Financial.Repository.",StringComparison.Ordinal)||n.StartsWith("TomasAI.IFM.Domain.Portfolio.OrderComposition.Repository.",StringComparison.Ordinal)||n.StartsWith("Hazelcast.",StringComparison.Ordinal)||n=="Microsoft.Extensions.Caching.Distributed.IDistributedCache"||n.Contains("IEsDailySnapshotCommandConsumer",StringComparison.Ordinal)||n.Contains("IEsDailySnapshotPostDecisionHandoff",StringComparison.Ordinal)||n.Contains("IEsDailySnapshotOpeningPreparation",StringComparison.Ordinal)||n=="TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeIntake"||n is "TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.IPortfolioEntryCommitApi" or "TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.IPortfolioOrderCompositionApi" or "TomasAI.IFM.Domain.Portfolio.Shared.Financial.IPortfolioFinancialApi";
 }
 static Exception Deny(Type t)=>new InvalidOperationException("PRESENTATION.ROOT.FINANCIAL_EVALUATOR_OR_HOST_DENIED:"+t.FullName);
 internal static void Close(IServiceCollection services,Container injector)
 {
  for(int i=services.Count-1;i>=0;i--){var d=services[i];if(typeof(IHostedService).IsAssignableFrom(d.ServiceType)){services.RemoveAt(i);continue;}if(!Forbidden(d.ServiceType))continue;if(d.IsKeyedService||d.ServiceType.ContainsGenericParameters){services.RemoveAt(i);continue;}var type=d.ServiceType;services[i]=ServiceDescriptor.Describe(type,_=>throw Deny(type),d.Lifetime);}
  var old=injector.Options.AllowOverridingRegistrations;injector.Options.AllowOverridingRegistrations=true;
  try{foreach(var p in injector.GetCurrentRegistrations().Where(p=>Forbidden(p.ServiceType)||Forbidden(p.ImplementationType)||typeof(IHostedService).IsAssignableFrom(p.ServiceType)).ToArray()){var type=p.ServiceType;injector.Register(type,()=>throw Deny(type),Lifestyle.Transient);}}finally{injector.Options.AllowOverridingRegistrations=old;}
  injector.ExpressionBuilt+=(_,a)=>{if(Forbidden(a.RegisteredServiceType)||Forbidden(a.Expression.Type)||typeof(IHostedService).IsAssignableFrom(a.RegisteredServiceType))throw Deny(a.RegisteredServiceType);};injector.Options.EnableAutoVerification=false;
 }
}
