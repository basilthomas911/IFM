using System.Globalization;
using TomasAI.IFM.Domain.BrokerAccount.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Order.Broker;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
namespace Ifm.FinancialPretradeOwner;
public sealed record FinancialBrokerCallbackScope(string AccountAlias,int PortfolioId,int FundId)
{
 public void Validate()
 {
  if(string.IsNullOrWhiteSpace(AccountAlias)||AccountAlias.Length>128||AccountAlias.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c)||c is '.' or '*' or '>')||PortfolioId<=0||FundId<=0)
   throw new InvalidDataException("PRETRADE.ACCESS.EXACT_CALLBACK_SCOPE_REQUIRED");
 }
}
/// <summary>Finite callback contracts of the normal account/order handlers, bound only to pinned case identities.
/// Inherited/dynamically constructed subjects cannot be inferred from literal Actor+Verb scanning.</summary>
public static class FinancialBrokerCallbackRoster
{
 public static bool OwnsActor(string actor)=>actor is BrokerAccountActorNames.Command or BrokerAccountActorNames.Event or BrokerAccountActorNames.Outcome or BrokerOrderActorNames.Command or BrokerOrderActorNames.Event;
 public static NormalOwnedNatsContract[] Build(FinancialBrokerCallbackScope scope)
 {
  scope.Validate();var account=scope.AccountAlias;
  var order=scope.PortfolioId.ToString(CultureInfo.InvariantCulture)+"."+scope.FundId.ToString(CultureInfo.InvariantCulture)+".*.*.*";
  string Outcome<T>()=>typeof(T).Name[..^"Event".Length];
  (bool Command,string Pattern)[] subjects=
  [
   (true,"Command."+BrokerAccountActorNames.Command+"."+RecordBrokerAccountSnapshotCommand.Verb+"."+account),
   (false,"Event."+BrokerAccountActorNames.Event+"."+BrokerAccountSnapshotObservedEvent.Verb+"."+account),
   (false,"Event."+BrokerAccountChangedEvent.Actor+"."+BrokerAccountOperationAppliedEvent.Verb+"."+account),
   (false,"Event."+BrokerAccountActorNames.Outcome+"."+Outcome<BrokerAccountSnapshotRecordedCompleteEvent>()+"."+account),
   (false,"Event."+BrokerAccountActorNames.Outcome+"."+Outcome<BrokerAccountSnapshotRecordedFailEvent>()+"."+account),
   (true,"Command."+RecordBrokerOrderObservationCommand.Actor+"."+RecordBrokerOrderObservationCommand.Verb+"."+order),
   (false,"Event."+BrokerOrderObservationReceivedEvent.Actor+"."+BrokerOrderObservationReceivedEvent.Verb+"."+order),
   (false,"Event."+BrokerOrderChangedEvent.Actor+"."+BrokerOrderChangedEvent.Verb+"."+order)
  ];
  // Request is the high-level producer operation; PUB/HPUB on the audited socket
  // independently requires publish for the same exact command subject.
  return subjects.SelectMany(s=>(s.Command?new[]{"request","publish","deliver"}:new[]{"publish","deliver","stream-subject"}).Select(op=>new NormalOwnedNatsContract(op,s.Pattern))).ToArray();
 }
}

