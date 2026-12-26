using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
namespace Ifm.FinancialPretradeOwner;
/// <summary>Selected exit policy only: one normal ATR owner and its published
/// seed/cache facts for the exact case's ES/day/FiveMinutes/14 entity.</summary>
public static class FinancialPreparedAtrRoster
{
 public static bool OwnsActor(string actor)=>actor is "FuturesAtrSignalCommand" or "FuturesAtrSignalEvent";
 public static NormalOwnedNatsContract[] Build(string contract,DateOnly date)
 {
  var entity=new FuturesAtrSignalEntityId(contract,date,TimeFrameType.FiveMinutes,14).Format();
  return new[]{new NormalOwnedNatsContract("request","Command.FuturesAtrSignalCommand.Start."+entity),new("publish","Command.FuturesAtrSignalCommand.Start."+entity),new("deliver","Command.FuturesAtrSignalCommand.Start."+entity)}
   .Concat(new[]{"Started","SignalGenerated","SignalGeneratedComplete","SignalGeneratedFail"}.SelectMany(verb=>new[]{"publish","deliver","stream-subject"}.Select(op=>new NormalOwnedNatsContract(op,"Event.FuturesAtrSignalEvent."+verb+"."+entity)))).ToArray();
 }
}
