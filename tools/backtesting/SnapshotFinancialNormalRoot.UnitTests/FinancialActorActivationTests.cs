using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
public sealed class FinancialActorActivationTests
{
 [Fact] public void Exact_financial_family_uses_only_normally_registered_actors_without_activation()
 {
  using var container=new SimpleInjector.Container();var config=new Microsoft.Extensions.Configuration.ConfigurationManager();
  var core=typeof(TomasAI.IFM.Application.Api.Server.Core.DependencyInjection.CoreServiceRegistration);
  core.GetMethod("RegisterGenericTypes",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!
   .Invoke(null,[container,config,Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,TimeProvider.System]);
  var registered=container.GetCurrentRegistrations().Select(r=>r.ServiceType).ToHashSet();
  var family=new FinancialRootActorRegistry();Assert.Equal(36,family.ActorTypes.Length);Assert.All(family.ActorTypes,t=>Assert.Contains(t,registered));
  Assert.Contains(typeof(TomasAI.IFM.Domain.Portfolio.ReferencePreparation.Function.Actor.PortfolioReferenceValidationFunctionActor),family.ImplementationTypes);
  Assert.Contains(typeof(TomasAI.IFM.Domain.Reference.Query.Actor.ReferenceQueryActor),family.ImplementationTypes);
  Assert.Contains(typeof(TomasAI.IFM.Domain.Reference.LookupType.Query.Actor.LookupTypeQueryActor),family.ImplementationTypes);
  Assert.Contains(typeof(TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Command.Actor.FuturesContractCommandActor),family.ImplementationTypes);
  Assert.Contains(typeof(TomasAI.IFM.Domain.BrokerAccount.Command.Actor.BrokerAccountCommandActor),family.ImplementationTypes);
  Assert.Contains(typeof(TomasAI.IFM.Domain.BrokerAccount.Event.Actor.BrokerAccountEventActor),family.ImplementationTypes);
  Assert.Contains(typeof(TomasAI.IFM.Domain.Trade.Order.Broker.Command.Actor.BrokerOrderCommandActor),family.ImplementationTypes);
  Assert.Contains(typeof(TomasAI.IFM.Domain.Trade.Order.Broker.Event.Actor.BrokerOrderEventActor),family.ImplementationTypes);
  var grant=typeof(TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant.Command.Actor.EsDailyStandingGrantCommandActor);
  Assert.True(TomasAI.IFM.Application.Api.Server.Core.DependencyInjection.EsDailyExecutionProfileBoundary.RequiresExplicitProfile(grant));
  Assert.DoesNotContain(grant,family.ImplementationTypes);
 }
 [Fact] public void Genuine_dependency_failure_preserves_original_exception_and_exact_requested_actor()
 {
  var actor=new FinancialRootActorRegistry().ActorTypes[0];var original=new InvalidOperationException("Controlled missing original dependency; no effects allowed");
  var factory=new FinancialRootActorFactory(_=>throw original,[actor]);
  var error=Assert.Throws<InvalidOperationException>(()=>factory.GetActor(actor));
  Assert.Same(original,error.InnerException);Assert.EndsWith(actor.FullName,error.Message,StringComparison.Ordinal);
 }
 [Fact] public void Added_normal_owner_contexts_and_state_projector_bindings_are_registered_without_activation()
 {
  using var container=new SimpleInjector.Container();var config=new Microsoft.Extensions.Configuration.ConfigurationManager();
  typeof(TomasAI.IFM.Application.Api.Server.Core.DependencyInjection.CoreServiceRegistration).GetMethod("RegisterGenericTypes",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!.Invoke(null,[container,config,Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,TimeProvider.System]);
  var registrations=container.GetCurrentRegistrations().ToDictionary(r=>r.ServiceType);
  void Context(Type actor,Type open,string implementation)
  {var type=open.MakeGenericType(actor);Assert.True(registrations.TryGetValue(type,out var r),type.FullName);Assert.Equal(implementation,r!.Registration.ImplementationType.Name);}
  Context(typeof(TomasAI.IFM.Domain.Portfolio.ReferencePreparation.Function.Actor.PortfolioReferenceValidationFunctionActor),typeof(IFunctionActorContext<>),"PortfolioReferenceValidationFunctionContext");
  Context(typeof(TomasAI.IFM.Domain.Reference.Query.Actor.ReferenceQueryActor),typeof(IQueryActorContext<>),"ReferenceQueryContext");
  Context(typeof(TomasAI.IFM.Domain.Reference.LookupType.Query.Actor.LookupTypeQueryActor),typeof(IQueryActorContext<>),"LookupTypeQueryContext");
  Context(typeof(TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Command.Actor.FuturesContractCommandActor),typeof(ICommandActorContext<>),"FuturesContractCommandContext");
  var projector=typeof(TomasAI.IFM.Application.EventProjector.Contracts.IEventProjector<>).MakeGenericType(typeof(TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Command.Actor.FuturesContractCommandActor));
  Assert.True(registrations.TryGetValue(projector,out var p),projector.FullName);Assert.Equal("FuturesContractEventProjector",p!.Registration.ImplementationType.Name);
 }
 [Fact] public void Null_or_wrong_activation_result_is_not_reported_as_a_successful_actor()
 {
  var actor=new FinancialRootActorRegistry().ActorTypes[0];var factory=new FinancialRootActorFactory(_=>new object(),[actor]);
  var error=Assert.Throws<InvalidOperationException>(()=>factory.GetActor(actor));Assert.Contains("IActor",error.InnerException!.Message);
 }
 [Fact] public void Foreign_or_realtime_requests_never_invoke_the_original_resolver()
 {
  var called=false;var factory=new FinancialRootActorFactory(_=>{called=true;throw new Exception();},[]);
  Assert.Throws<InvalidOperationException>(()=>factory.GetActor(typeof(string)));
  Assert.Throws<InvalidOperationException>(()=>factory.CreateRealtimeReplacement(typeof(string)));Assert.False(called);
 }
}
