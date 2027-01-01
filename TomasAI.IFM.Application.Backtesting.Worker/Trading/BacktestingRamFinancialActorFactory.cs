using SimpleInjector;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Actual normal actor constructors restricted to the selected financial/deployment population.</summary>
sealed class BacktestingRamFinancialActorFactory(Container container,BacktestingRamFinancialActorRegistry registry):IActorFactory
{
 readonly HashSet<Type> allowed=registry.ActorTypes.ToHashSet();
 public IActor GetActor(Type type)
 {
  if(!allowed.Contains(type))throw new InvalidOperationException("BACKTEST.RAM.ACTOR_OUTSIDE_SELECTED_POPULATION:"+type.FullName);
  try{return container.GetInstance(type) as IActor??throw new InvalidOperationException("Actual selected actor required.");}
  catch(Exception error){throw new InvalidOperationException("BACKTEST.RAM.ACTOR_ACTIVATION_FAILED:"+type.FullName,error);}
 }
 public IActor CreateRealtimeReplacement(Type type)=>throw new InvalidOperationException("BACKTEST.RAM.REALTIME_REPLACEMENT_UNSELECTED:"+type.FullName);
}