using SimpleInjector;
using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Construction evidence from the original singleton factory. Lookup never constructs a broker.</summary>
internal static class FinancialRootBrokerConstruction
{
 sealed class State{internal readonly object Gate=new();internal bool Entered;internal ITradeBroker? Actual;internal InstanceProducer? Registration;}
 static readonly ConditionalWeakTable<Container,State> states=new();
 internal static void Register(Container original,Func<ITradeBroker> factory)
 {
  var state=new State();states.Add(original,state);
  original.RegisterSingleton<ITradeBroker>(()=>{lock(state.Gate)state.Entered=true;var broker=factory();lock(state.Gate)state.Actual=broker;return broker;});
  state.Registration=original.GetCurrentRegistrations().Single(x=>x.ServiceType==typeof(ITradeBroker));
 }
 internal static ITradeBroker? ReadAlreadyConstructed(Container original)
 {
  if(!states.TryGetValue(original,out var state)||!ReferenceEquals(state.Registration,original.GetCurrentRegistrations().SingleOrDefault(x=>x.ServiceType==typeof(ITradeBroker))))throw new InvalidOperationException("PRETRADE.PARTIAL.ORIGINAL_BROKER_CONSTRUCTION_EVIDENCE_REQUIRED");
  lock(state.Gate){if(state.Actual is{} broker)return broker;if(state.Entered)throw new InvalidOperationException("PRETRADE.PARTIAL.BROKER_CONSTRUCTION_UNCERTAIN_RETAINED");return null;}
 }
}
