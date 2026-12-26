using Ifm.ResearchNormalPreparation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.ProjectionOutcomes;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;

namespace Ifm.FinancialPretradeOwner;

/// <summary>The archive import command has a Verb literal but obtains its actor from
/// ActivateEsDailySessionCommand. The normal literal roster cannot discover this
/// contract. Reference projection outcome subjects are likewise constructed by
/// their normal projector at runtime. Declare only the original recipe's exact
/// prior sessions, seven parameter sets, assignment and execution catalog keys.</summary>
public static class FinancialPreparedHistoryRoster
{
 public static NormalOwnedNatsContract[] Build(ResearchPreparationRecipe recipe,Guid run)
 {
  ResearchPreparationInputs.Validate(recipe);
  if(run==Guid.Empty||recipe.Rows.Any(r=>r.Contract.Length!=10||!r.Contract.StartsWith("ES",StringComparison.Ordinal)||r.Contract.AsSpan(2).ContainsAnyExceptInRange('0','9')))
   throw new InvalidDataException("PRETRADE.ACCESS.EXACT_PREPARED_HISTORY_SCOPE_REQUIRED");
  var result=recipe.Rows.OrderBy(r=>r.Date).SelectMany(row=>
  {
   var session=new EsDailySessionEntityId(run,row.Date,row.Contract,"RawWithInitialBarCalibration.v1");
   var subject="Command."+ActivateEsDailySessionCommand.Actor+"."+ImportEsDailyArchiveSessionCommand.Verb+"."+session.Format();
   // RequestAsync checks request; actual PUB/HPUB checks publish independently;
   // the normal command consumer then checks deliver. No Function alias is added.
   return new[]{"request","publish","deliver"}.Select(op=>new NormalOwnedNatsContract(op,subject));
  }).ToList();
  string Verb<T>()=>typeof(T).Name[..^"Event".Length];
  void Event(string actor,string verb,string entity)=>result.AddRange(new[]{"publish","deliver","stream-subject"}.Select(op=>new NormalOwnedNatsContract(op,"Event."+actor+"."+verb+"."+entity)));
  var sets=Enum.GetValues<EsDailyStrategyKind>().Select(kind=>EsDailyExecutionCatalog.Id("strategy/"+kind)).Append(EsDailyExecutionCatalog.Id("filter")).Append(EsDailyExecutionCatalog.Id("guard")).Append(run);
  foreach(var id in sets)
  {
   var entity=new ParameterSetEntityId(id).Format();
   foreach(var verb in new[]{Verb<ParameterSetCreatedCompleteEvent>(),Verb<ParameterSetCreatedFailEvent>(),Verb<ParameterSetDraftSavedCompleteEvent>(),Verb<ParameterSetDraftSavedFailEvent>(),Verb<ParameterSetVersionPublishedCompleteEvent>(),Verb<ParameterSetVersionPublishedFailEvent>()})Event("ParameterSetEvent",verb,entity);
  }
  var assignment=new ParameterAssignmentEntityId(EsDailyParameterScopeModel.AssignmentId(EsDailyParameterScopeModel.Create(recipe.AccountAlias,recipe.FundId,recipe.PortfolioId))).Format();
  Event("ParameterAssignmentEvent",Verb<ParameterAssignmentAssignedCompleteEvent>(),assignment);Event("ParameterAssignmentEvent",Verb<ParameterAssignmentAssignedFailEvent>(),assignment);
  foreach(var key in CatalogKeys(recipe))
  {
   var entity=StrategyCatalogLifecycleCommand.Address(key).Format();
   // Both concrete commands inherit Actor. The literal scanner's Event fallback
   // for Publish does not grant the actual Command request/wire/delivery route.
   foreach(var verb in new[]{SaveStrategyCatalogDraftCommand.Verb,PublishStrategyCatalogVersionCommand.Verb})
    result.AddRange(new[]{"request","publish","deliver"}.Select(op=>new NormalOwnedNatsContract(op,"Command."+StrategyCatalogLifecycleCommand.Actor+"."+verb+"."+entity)));
   foreach(var verb in new[]{Verb<StrategyCatalogDraftSavedCompleteEvent>(),Verb<StrategyCatalogDraftSavedFailEvent>(),Verb<StrategyCatalogVersionPublishedCompleteEvent>(),Verb<StrategyCatalogVersionPublishedFailEvent>()})Event("StrategyCatalogEvent",verb,entity);
  }
  return result.ToArray();
 }
 // Same public deterministic ID owner and role keys as EsDailyExecutionCatalog.Create.
 // Product/exchange affect definition payloads, never these route addresses.
 public static CatalogKey[] CatalogKeys(ResearchPreparationRecipe recipe)
 {
  ResearchPreparationInputs.Validate(recipe);
  (StrategyCatalogKind Kind,string Role)[] roles=[(StrategyCatalogKind.Family,"family"),(StrategyCatalogKind.Structure,"structure"),(StrategyCatalogKind.Strategy,"strategy"),(StrategyCatalogKind.Variant,"variant"),(StrategyCatalogKind.ParameterSchema,"composition-schema"),(StrategyCatalogKind.ParameterSet,"composition-rules"),(StrategyCatalogKind.Deployment,"deployment")];
  return Enum.GetValues<EsDailyStrategyKind>().SelectMany(kind=>roles.Select(r=>new CatalogKey(r.Kind,EsDailyExecutionCatalog.Id(EsDailyPolicyIds.ExecutionCode(kind)+"/"+r.Role),EsDailyExecutionCatalog.Workflow(kind,recipe.StopRiskPolicy).Deployment.Version))).ToArray();
 }
}
