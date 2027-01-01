using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialRecoveryComposition;
public sealed class RecoveryFinancialActorRegistry:IActorRegistry
{
 public Type[] ImplementationTypes=>[
  typeof(TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command.Actor.GeneralLedgerCommandActor),
  typeof(TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command.Actor.LedgerConfigurationCommandActor),
  typeof(TomasAI.IFM.Domain.Portfolio.CapacityReservation.Command.Actor.CapacityReservationCommandActor),
  typeof(TomasAI.IFM.Domain.Portfolio.FinancialPolicy.Command.Actor.PortfolioFinancialPolicyCommandActor),
  typeof(TomasAI.IFM.Domain.Portfolio.GeneralLedger.Query.Actor.GeneralLedgerQueryActor),
  typeof(TomasAI.IFM.Domain.Portfolio.CapacityReservation.Query.Actor.CapacityReservationQueryActor),
  typeof(TomasAI.IFM.Domain.Portfolio.FinancialPolicy.Query.Actor.PortfolioFinancialPolicyQueryActor)];
 public Type[] ActorTypes=>ImplementationTypes.Select(t=>typeof(IActor<>).MakeGenericType(t)).ToArray();
}
