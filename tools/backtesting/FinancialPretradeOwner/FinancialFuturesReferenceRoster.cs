using System.Globalization;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Shared.Events;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;

namespace Ifm.FinancialPretradeOwner;

/// <summary>The pinned ES outright is created through the normal source owner,
/// then the Fund owner may change its rollover marker. Permit only Add/Change
/// and their exact original contract event subjects for that pinned outright.</summary>
public static class FinancialFuturesReferenceRoster
{
 public static bool OwnsActor(string actor)=>actor is ChangeFuturesContractCommand.Actor or FuturesContractChangedEvent.Actor;
 public static NormalOwnedNatsContract[] Build(string contract)
 {
  if(contract.Length!=10||!contract.StartsWith("ES",StringComparison.Ordinal)||!DateOnly.TryParseExact(contract.AsSpan(2),"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))throw new InvalidDataException("PRETRADE.ACCESS.EXACT_CURRENT_ES_CONTRACT_REQUIRED");
  var entity=new FuturesContractId(contract,"ES",date).Format();
  var result=new[]{AddFuturesContractCommand.Verb,ChangeFuturesContractCommand.Verb}.SelectMany(verb=>new[]{"request","publish","deliver"}.Select(op=>new NormalOwnedNatsContract(op,"Command."+ChangeFuturesContractCommand.Actor+"."+verb+"."+entity))).ToList();
  foreach(var verb in new[]{FuturesContractAddedEvent.Verb,FuturesContractAddedCompleteEvent.Verb,FuturesContractAddedFailEvent.Verb,FuturesContractChangedEvent.Verb,FuturesContractChangedCompleteEvent.Verb,FuturesContractChangedFailEvent.Verb})result.AddRange(new[]{"publish","deliver","stream-subject"}.Select(op=>new NormalOwnedNatsContract(op,"Event."+FuturesContractChangedEvent.Actor+"."+verb+"."+entity)));
  return result.ToArray();
 }
}
