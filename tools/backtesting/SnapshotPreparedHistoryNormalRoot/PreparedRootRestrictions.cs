using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SimpleInjector;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
internal static class PreparedRootRestrictions
{
 internal static bool Forbidden(Type t)
 {
  var n=t.FullName??t.Name;
  return n.StartsWith("TomasAI.IFM.Application.TradeBroker.",StringComparison.Ordinal)||n.StartsWith("TomasAI.IFM.Framework.TradeBroker.",StringComparison.Ordinal)||
   n.StartsWith("TomasAI.IFM.Domain.Portfolio.Execution.",StringComparison.Ordinal)||n.StartsWith("TomasAI.IFM.Domain.Portfolio.Financial.Repository.",StringComparison.Ordinal)||n.StartsWith("TomasAI.IFM.Domain.Portfolio.OrderComposition.Repository.",StringComparison.Ordinal)||
   n is "TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.IPortfolioEntryCommitApi" or "TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.IPortfolioOrderCompositionApi" or "TomasAI.IFM.Domain.Portfolio.Shared.Financial.IPortfolioFinancialApi" or "TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.IPortfolioFundOrderReader"||
   n.StartsWith("Hazelcast.",StringComparison.Ordinal)||n=="Microsoft.Extensions.Caching.Distributed.IDistributedCache"||n=="TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeIntake";
 }
 static InvalidOperationException Deny(Type t)=>new("PREPARED.ROOT.FINANCIAL_OR_HOST_RESOLUTION_DENIED:"+t.FullName);
 internal static void Close(IServiceCollection services,Container injector)
 {
  for(var i=services.Count-1;i>=0;i--)
  {
   var d=services[i];if(typeof(IHostedService).IsAssignableFrom(d.ServiceType)&&!PreparedManualOwningServices.IsManualOwner(d.ServiceType)){services.RemoveAt(i);continue;}
   if(!Forbidden(d.ServiceType))continue;
   if(d.IsKeyedService||d.ServiceType.ContainsGenericParameters){services.RemoveAt(i);continue;}
   var type=d.ServiceType;services[i]=ServiceDescriptor.Describe(type,_=>throw Deny(type),d.Lifetime);
  }
  var blocked=injector.GetCurrentRegistrations().Where(p=>Forbidden(p.ServiceType)||Forbidden(p.ImplementationType)||typeof(IHostedService).IsAssignableFrom(p.ServiceType)).ToArray();
  var old=injector.Options.AllowOverridingRegistrations;injector.Options.AllowOverridingRegistrations=true;
  try{foreach(var p in blocked){var t=p.ServiceType;injector.Register(t,()=>throw Deny(t),Lifestyle.Transient);}}finally{injector.Options.AllowOverridingRegistrations=old;}
  injector.ExpressionBuilt+=(_,a)=>{if(Forbidden(a.RegisteredServiceType)||Forbidden(a.Expression.Type)||typeof(IHostedService).IsAssignableFrom(a.RegisteredServiceType))throw Deny(a.RegisteredServiceType);};
  injector.Options.EnableAutoVerification=false;
 }
}
