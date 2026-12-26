using System.Reflection;
using TomasAI.IFM.Domain.Portfolio.Projection;
using TomasAI.IFM.Domain.Portfolio.Shared.Identities;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
namespace Ifm.FinancialPretradeOwner;

/// <summary>Normal PortfolioEventStore publishes accepted source events on its
/// Portfolio/PortfolioFund/PortfolioFinancialPolicy aliases. Bind only the
/// selected concrete projectors' compiled event verbs and this case's identities.</summary>
public static class FinancialPortfolioSourceRoster
{
 public static NormalOwnedNatsContract[] Build(int portfolioId,int fundId,int policyId)
 {
  if(portfolioId<=0||fundId<=0||policyId<=0)throw new InvalidDataException("PRETRADE.ACCESS.EXACT_PORTFOLIO_SOURCE_IDENTITIES_REQUIRED");
  var subjects=new List<string>();
  Add(typeof(PortfolioEventProjector),"Portfolio",new PortfolioId(portfolioId).Format());
  Add(typeof(PortfolioFundEventProjector),"PortfolioFund",new PortfolioFundId(portfolioId,fundId).Format());
  Add(typeof(PortfolioFinancialPolicyEventProjector),"PortfolioFinancialPolicy",new PortfolioFinancialPolicyId(portfolioId,policyId).Format());
  return subjects.Distinct(StringComparer.Ordinal).SelectMany(subject=>new[]{"publish","deliver","stream-subject"}.Select(op=>new NormalOwnedNatsContract(op,subject))).ToArray();
  void Add(Type projector,string sourceActor,string entity)
  {
   var field=projector.GetField("Types",BindingFlags.Static|BindingFlags.NonPublic)??throw new MissingFieldException(projector.FullName,"Types");
   var types=(field.GetValue(null) as IEnumerable<Type>)?.ToArray()??throw new InvalidDataException("PRETRADE.ACCESS.COMPILED_PROJECTOR_EVENTS_REQUIRED");
   if(types.Length is <1 or >64)throw new InvalidDataException("PRETRADE.ACCESS.BOUNDED_PROJECTOR_EVENTS_REQUIRED");
   foreach(var type in types){var verb=type.GetField("Verb",BindingFlags.Public|BindingFlags.Static|BindingFlags.FlattenHierarchy);if(verb is not{IsLiteral:true}||verb.GetRawConstantValue() is not string name||name!=type.Name)throw new InvalidDataException("PRETRADE.ACCESS.NORMAL_SOURCE_EVENT_NAME_REQUIRED");subjects.Add("Event."+sourceActor+"."+name+"."+entity);}
  }
 }
}
