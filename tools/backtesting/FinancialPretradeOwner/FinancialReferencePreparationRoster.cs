using TomasAI.IFM.Domain.Portfolio.Shared.Preparation;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;

namespace Ifm.FinancialPretradeOwner;

/// <summary>Only the normal reference-validation Function and its read-only
/// prerequisites. ForOwnerCommand creates a fresh GUID entity at invocation;
/// permit exactly one entity token on this run-owned private NATS route.
/// Normal payload validation, Portfolio guards and original causal SQL ownership
/// remain responsible for the request's financial identities and evidence.</summary>
public static class FinancialReferencePreparationRoster
{
 public static bool OwnsActor(string actor)=>actor is ValidatePortfolioReferenceCommand.Actor or "ReferenceQuery" or "LookupTypeQuery";
 public static NormalOwnedNatsContract[] Build()
 {
  var subjects=new[]{"Function."+ValidatePortfolioReferenceCommand.Actor+"."+ValidatePortfolioReferenceCommand.Verb+".*","Query.ReferenceQuery.StrategyCatalog.none","Query.ReferenceQuery.GetLookupDefinitions.none","Query.ReferenceQuery.GetTradeStrategySymbols.none","Query.LookupTypeQuery.GetLookupTypes.none"};
  return subjects.SelectMany(s=>new[]{"request","publish","deliver"}.Select(op=>new NormalOwnedNatsContract(op,s))).ToArray();
 }
}
