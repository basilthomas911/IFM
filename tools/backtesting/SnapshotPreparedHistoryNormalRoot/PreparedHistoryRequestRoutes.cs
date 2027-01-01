using System.Reflection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.MarketData.Shared.Queries;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
public sealed record PreparedRequestOwner(string Request,string Actor,string Verb,string ActualOwner);
/// <summary>Checks the exact normal request owners before any raw import. Reads immutable normal
/// DTO constants/owning parse maps; never constructs an actor, connects or registers an alternate handler.</summary>
public static class PreparedHistoryRequestRoutes
{
 static readonly Type[] requests=[typeof(ImportEsDailyArchiveSessionCommand),typeof(AcceptEsDailyHistorySessionCommand),typeof(CalculateEsDailyGuardCommand),typeof(GetEsDailyHistoryQuery),typeof(GetEsDailySessionQuery),typeof(BeginEsDailyDeploymentCommand),typeof(AdvanceEsDailyDeploymentCommand),typeof(ResumeEsDailyDeploymentCommand),typeof(CreateParameterSetCommand),typeof(SaveParameterDraftCommand),typeof(PublishParameterVersionCommand),typeof(AssignParameterVersionCommand),typeof(GetParameterAssignmentQuery),typeof(GetAssignedEsDailyPublicationBundleQuery),typeof(GetParameterSetVersionQuery),typeof(GetParameterSetStateQuery),typeof(PrepareParameterCommandQuery),typeof(GetParameterCommandEvidenceQuery),typeof(SaveStrategyCatalogDraftCommand),typeof(PublishStrategyCatalogVersionCommand),typeof(GetFuturesContractQuery),typeof(GetOnTheRunFuturesContractQuery)];
 public static PreparedRequestOwner[] Inspect(PreparedHistoryActorRegistry actual)=>Require(actual.ImplementationTypes);
 internal static PreparedRequestOwner[] Require(Type[] owners)
 {
  var result=new List<PreparedRequestOwner>();foreach(var request in requests)
  {
   string Constant(Type type,string name)=>(string)(type.GetField(name,BindingFlags.Public|BindingFlags.Static|BindingFlags.FlattenHierarchy)?.GetValue(null)??throw new InvalidDataException("PREPARED.ROOT.REQUEST_CONSTANT_MISSING:"+type.Name+"."+name));
   var actor=request==typeof(ImportEsDailyArchiveSessionCommand)?ActivateEsDailySessionCommand.Actor:Constant(request,"Actor");var verb=Constant(request,"Verb");var selected=owners.Where(t=>(string?)t.GetField("ActorName",BindingFlags.Public|BindingFlags.Static)?.GetValue(null)==actor).ToArray();
   if(selected.Length!=1)throw new InvalidDataException("PREPARED.ROOT.REQUIRED_REQUEST_ROUTE_UNBOUND:"+request.Name+":"+actor);
   var owner=selected[0];var parse=owner.GetField("_parseMap",BindingFlags.NonPublic|BindingFlags.Static)??throw new InvalidDataException("PREPARED.ROOT.ACTUAL_PARSE_MAP_REQUIRED:"+owner.Name);
   if(parse.FieldType.GetMethod("ContainsKey")?.Invoke(parse.GetValue(null),[verb]) is not true)throw new InvalidDataException("PREPARED.ROOT.ACTUAL_REQUEST_VERB_UNBOUND:"+request.Name+":"+verb);
   result.Add(new(request.FullName!,actor,verb,owner.FullName!));
  }
  return result.ToArray();
 }
}
