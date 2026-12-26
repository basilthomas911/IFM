using System.Reflection;
using TomasAI.IFM.Domain.Portfolio.Shared.Identities;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
namespace Ifm.FinancialPretradeOwner;
public sealed record FinancialOwnedHandlerTopics(string Kind,string Implementation,string Actor,string Entity,string[] Verbs);
/// <summary>Finite normal handler maps and projector source names; no actor is invoked.</summary>
public static class FinancialOwnedHandlerRoster
{
 static readonly (string Type,string Kind,string Scope)[] owners=[
 ("Command.Actor.PortfolioCommandActor","Command","portfolio"),("Fund.Command.Actor.PortfolioFundCommandActor","Command","fund"),("FinancialPolicy.Command.Actor.PortfolioFinancialPolicyCommandActor","Command","policy"),("GeneralLedger.Command.Actor.LedgerConfigurationCommandActor","Command","portfolio"),("GeneralLedger.Command.Actor.GeneralLedgerCommandActor","Command","portfolio"),("CapacityReservation.Command.Actor.CapacityReservationCommandActor","Command","reservation"),
 ("Query.Actor.PortfolioQueryActor","Query","portfolio"),("Fund.Query.Actor.PortfolioFundQueryActor","Query","fund"),("FinancialPolicy.Query.Actor.PortfolioFinancialPolicyQueryActor","Query","policy"),("GeneralLedger.Query.Actor.GeneralLedgerQueryActor","Query","portfolio"),("CapacityReservation.Query.Actor.CapacityReservationQueryActor","Query","portfolio")];
 static Type TypeOf(string name)=>typeof(TomasAI.IFM.Domain.Portfolio.Command.Actor.PortfolioCommandActor).Assembly.GetType("TomasAI.IFM.Domain.Portfolio."+name,true)!;
 static string Name(Type t)=>t.GetField("ActorName",BindingFlags.Public|BindingFlags.Static|BindingFlags.FlattenHierarchy)?.GetRawConstantValue() as string??throw new MissingFieldException(t.FullName,"ActorName");
 public static bool OwnsActor(string actor)=>owners.Any(x=>Name(TypeOf(x.Type))==actor);
 public static FinancialOwnedHandlerTopics[] Inventory(int portfolioId,int fundId,int policyId)
 {
  if(portfolioId<=0||fundId<=0||policyId<=0)throw new InvalidDataException("PRETRADE.ACCESS.EXACT_FINANCIAL_IDENTITIES_REQUIRED");
  var portfolio=new PortfolioId(portfolioId).Format();var fund=new PortfolioFundId(portfolioId,fundId).Format();var policy=new PortfolioFinancialPolicyId(portfolioId,policyId).Format();
  return owners.Select(x=>{var t=TypeOf(x.Type);var map=t.GetField("_parseMap",BindingFlags.NonPublic|BindingFlags.Static)?.GetValue(null)??throw new MissingFieldException(t.FullName,"_parseMap");var verbs=(map.GetType().GetProperty("Keys")?.GetValue(map) as IEnumerable<string>)?.Order(StringComparer.Ordinal).ToArray()??throw new InvalidDataException("PRETRADE.ACCESS.NORMAL_HANDLER_MAP_REQUIRED");if(verbs.Length is <1 or >64||verbs.Any(v=>v.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_')))throw new InvalidDataException("PRETRADE.ACCESS.BOUNDED_HANDLER_VERBS_REQUIRED");return new FinancialOwnedHandlerTopics(x.Kind,t.FullName!,Name(t),x.Scope switch{"fund"=>fund,"policy"=>policy,"reservation"=>portfolio+".*",_=>portfolio},verbs);}).ToArray();
 }
 public static NormalOwnedNatsContract[] Build(int portfolioId,int fundId,int policyId)
 {
  var result=new HashSet<NormalOwnedNatsContract>();
  foreach(var a in Inventory(portfolioId,fundId,policyId))foreach(var verb in a.Verbs){foreach(var kind in a.Kind=="Command"?new[]{"Command","Function"}:new[]{"Query"})foreach(var op in new[]{"request","publish","deliver"})Add(kind,a.Actor,verb,a.Kind=="Query"?QueryEntity(a.Actor,verb):a.Entity,op);if(a.Kind=="Command")foreach(var kind in new[]{"Event","Notify","Realtime"})foreach(var op in new[]{"publish","deliver","stream-subject"})Add(kind,a.Actor,verb,a.Entity,op);}
  foreach(var item in new[]{("GeneralLedger.Projection.LedgerConfigurationProjector","LedgerConfigurationCommand",portfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture)),("GeneralLedger.Projection.GeneralLedgerProjector","GeneralLedgerCommand",portfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture)),("CapacityReservation.Projection.CapacityLifecycleProjector","CapacityReservationCommand",portfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture)+".*")}){
   var t=TypeOf(item.Item1);var types=(t.GetField("Types",BindingFlags.NonPublic|BindingFlags.Static)?.GetValue(null) as IEnumerable<Type>)?.ToArray()??throw new MissingFieldException(t.FullName,"Types");if(types.Length is <1 or >64)throw new InvalidDataException("PRETRADE.ACCESS.BOUNDED_COMPLETION_TYPES_REQUIRED");foreach(var type in types)foreach(var kind in new[]{"Event","Notify","Realtime"})foreach(var op in new[]{"publish","deliver","stream-subject"})Add(kind,item.Item2,type.Name,item.Item3,op);
  }
  foreach(var actor in new[]{"PortfolioReferenceValidationEvent","FinancialAuthorityPreparationEvent","FinancialBookPreparationEvent"})foreach(var verb in new[]{"Completed","Failed"})foreach(var op in new[]{"publish","deliver","stream-subject"})Add("Event",actor,verb,"*",op);
  return result.OrderBy(x=>x.Operation,StringComparer.Ordinal).ThenBy(x=>x.Pattern,StringComparer.Ordinal).ToArray();
  string QueryEntity(string actor,string verb)=>actor switch
  {
   "PortfolioQuery" when verb=="GetPortfolios"=>"page",
   "PortfolioFundQuery" when verb is "GetFunds" or "ResolveForSelection" or "GetPortfolioFundStrategySnapshot" or "GetPortfolioFundStrategyReferenceCombinations"=>portfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture),
   "PortfolioFundQuery" when verb is "GetFundOrderByOrderId" or "GetFundOrderTradeByTradeId" or "GetFundCompositionByWorkflow" or "GetFundOrderTradesPage" or "GetFundOrderTradeActions"=>"*",
   "PortfolioFinancialPolicyQuery" when verb=="GetPortfolioFinancialPolicy"=>policyId.ToString(System.Globalization.CultureInfo.InvariantCulture),
   "PortfolioFinancialPolicyQuery"=>portfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture),
   _=>Inventory(portfolioId,fundId,policyId).Single(a=>a.Actor==actor).Entity
  };
  void Add(string kind,string actor,string verb,string entity,string op)=>result.Add(new(op,kind+"."+actor+"."+verb+"."+entity));
 }
}

