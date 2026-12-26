using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SimpleInjector;
namespace Ifm.SnapshotFinancialNormalRoot;
internal static class FinancialRootRestrictions
{
 static bool ForbiddenHosted(Type type)=>typeof(IHostedService).IsAssignableFrom(type)&&type!=typeof(TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPaperOwner)&&type!=typeof(TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailySnapshotPreparationOwner)&&type!=typeof(TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailySnapshotFinancialOwner);
 static bool Forbidden(Type type)
 {
  var n=type.FullName??type.Name;
  return n.StartsWith("Hazelcast.",StringComparison.Ordinal)||n=="Microsoft.Extensions.Caching.Distributed.IDistributedCache"||
   n is "System.Net.Http.IHttpClientFactory" or "System.Net.Http.HttpClient"||
   n.StartsWith("TomasAI.IFM.Framework.MarketData.DataBento",StringComparison.Ordinal)||n.StartsWith("TomasAI.IFM.Framework.MarketData.FinancialModelingPrep",StringComparison.Ordinal);
 }
 static Exception Deny(Type type)=>new InvalidOperationException("FINANCIAL.ROOT.LIVE_SERVICE_OR_FULL_HOST_FORBIDDEN:"+type.FullName);
 public static void Close(IServiceCollection services,Container injector)
 {
  for(var i=services.Count-1;i>=0;i--)
  {
   var d=services[i];if(ForbiddenHosted(d.ServiceType)){services.RemoveAt(i);continue;}
   if(!Forbidden(d.ServiceType))continue;
   if(d.IsKeyedService||d.ServiceType.ContainsGenericParameters){services.RemoveAt(i);continue;}
   var type=d.ServiceType;services[i]=ServiceDescriptor.Describe(type,_=>throw Deny(type),d.Lifetime);
  }
  var blocked=injector.GetCurrentRegistrations().Where(p=>Forbidden(p.ServiceType)||Forbidden(p.ImplementationType)||ForbiddenHosted(p.ServiceType)).ToArray();
  var previous=injector.Options.AllowOverridingRegistrations;injector.Options.AllowOverridingRegistrations=true;
  try{foreach(var p in blocked){var t=p.ServiceType;injector.Register(t,()=>throw Deny(t),Lifestyle.Transient);}}
  finally{injector.Options.AllowOverridingRegistrations=previous;}
  injector.ExpressionBuilt+=(_,e)=>{if(Forbidden(e.RegisteredServiceType)||Forbidden(e.Expression.Type)||ForbiddenHosted(e.RegisteredServiceType))throw Deny(e.RegisteredServiceType);};
  injector.Options.EnableAutoVerification=false;
 }
}
