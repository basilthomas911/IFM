using System.Text.Json;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Domain.MarketData.Shared.Events;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace Ifm.SnapshotPreparationController;
/// <summary>Closed metadata-only policy over exact normal schema sources and event DTOs.
/// No native FramesObserved, strategy decision, trade, portfolio or financial event is admitted.</summary>
public static class PreparationMetadataPolicy
{
 static readonly HashSet<string> declared=new(StringComparer.Ordinal)
 {"public.business_subscription_projection_issue","public.business_subscription_projection_receipt","public.event_aggregate_checkpoint","public.event_log","public.event_name_id","public.event_projector_outbox","public.event_projector_state","public.event_projector_stream_checkpoint","public.event_stream_id","public.futures_iti_epoch_bridge","public.futures_iti_epoch_seal","public.futures_iti_input_checkpoint","public.futures_iti_input_journal","public.futures_iti_journal_root","public.risk_history_projection_issue","public.risk_history_projection_progress","public.risk_history_projection_receipt","reference.instrument_definition","reference.instrument_definition_product","reference.instrument_definition_selection","reference.instrument_definition_selection_status","reference.instrument_definition_snapshot","reference.lookup_type","reference.mdi_forward_loss_ratio","reference.product_description","reference.scheduled_job","reference.scheduled_job_days","reference.trade_strategy_family","reference.trade_strategy_family_catalog","reference.trade_strategy_symbol","reference_configuration.","reference_configuration.configuration_baseline_application","reference_configuration.es_daily_deployment_owner","reference_configuration.intrinsic_time_strategy_workflow_parameter_set","reference_configuration.legacy_trade_strategy_family_mapping","reference_configuration.lookup_definition","reference_configuration.market_condition_assessment_parameter_set","reference_configuration.market_condition_parameter_set","reference_configuration.order_composition_parameter_set","reference_configuration.parameter_area","reference_configuration.parameter_assignment","reference_configuration.parameter_assignment_revision","reference_configuration.parameter_catalog_assignment","reference_configuration.parameter_catalog_assignment_reference","reference_configuration.parameter_catalog_assignment_scope","reference_configuration.parameter_catalog_audit","reference_configuration.parameter_catalog_audit_after","reference_configuration.parameter_catalog_audit_after_assignment","reference_configuration.parameter_catalog_audit_after_assignment_reference","reference_configuration.parameter_catalog_audit_after_assignment_scope","reference_configuration.parameter_catalog_audit_after_reference","reference_configuration.parameter_catalog_audit_before","reference_configuration.parameter_catalog_audit_before_assignment","reference_configuration.parameter_catalog_audit_before_assignment_reference","reference_configuration.parameter_catalog_audit_before_assignment_scope","reference_configuration.parameter_catalog_audit_before_reference","reference_configuration.parameter_catalog_migration","reference_configuration.parameter_catalog_operation","reference_configuration.parameter_catalog_startup","reference_configuration.parameter_catalog_startup_plan","reference_configuration.parameter_catalog_startup_plan_issues","reference_configuration.parameter_catalog_startup_plan_steps","reference_configuration.parameter_catalog_startup_plan_steps_consumers","reference_configuration.parameter_catalog_startup_plan_steps_consumers_key","reference_configuration.parameter_catalog_startup_plan_steps_key","reference_configuration.parameter_catalog_startup_report","reference_configuration.parameter_catalog_startup_report_outcomes","reference_configuration.parameter_catalog_startup_report_outcomes_key","reference_configuration.parameter_catalog_startup_scopes","reference_configuration.parameter_catalog_startup_scopes_reference","reference_configuration.parameter_catalog_startup_scopes_scope","reference_configuration.parameter_catalog_startup_state","reference_configuration.parameter_catalog_startup_versions","reference_configuration.parameter_catalog_startup_versions_legacy_source","reference_configuration.parameter_catalog_startup_versions_reference","reference_configuration.parameter_catalog_version","reference_configuration.parameter_catalog_version_legacy_source","reference_configuration.parameter_catalog_version_reference","reference_configuration.parameter_component","reference_configuration.parameter_futures_iti_signal","reference_configuration.parameter_futures_iti_signal_default_trading_days","reference_configuration.parameter_iron_condor_market_selection","reference_configuration.parameter_iron_condor_market_selection_symbols","reference_configuration.parameter_legacy_reference","reference_configuration.parameter_operation","reference_configuration.parameter_option_volatility_consumer_rules","reference_configuration.parameter_option_volatility_consumer_rules_numerical_rules","reference_configuration.parameter_option_volatility_retention","reference_configuration.parameter_option_volatility_retention_historical_sources","reference_configuration.parameter_option_volatility_retention_isolated_environments","reference_configuration.parameter_option_volatility_series","reference_configuration.parameter_option_volatility_series_eligible_product_families","reference_configuration.parameter_option_volatility_series_pricers","reference_configuration.parameter_option_volatility_series_pricers_pricer_versions","reference_configuration.parameter_projection_pending","reference_configuration.parameter_projection_record","reference_configuration.parameter_regime_discovery","reference_configuration.parameter_regime_discovery_data_quality","reference_configuration.parameter_regime_discovery_data_quality_approved_c_65f3d75001b7","reference_configuration.parameter_regime_discovery_data_quality_supported__450c80e543a1","reference_configuration.parameter_regime_discovery_freshness","reference_configuration.parameter_regime_discovery_fusion","reference_configuration.parameter_regime_discovery_horizon","reference_configuration.parameter_regime_discovery_horizon_time_frames","reference_configuration.parameter_regime_discovery_market_structure","reference_configuration.parameter_regime_discovery_observation_metrics","reference_configuration.parameter_regime_discovery_signal_metrics","reference_configuration.parameter_regime_discovery_signal_requirements","reference_configuration.parameter_regime_discovery_trend","reference_configuration.parameter_regime_discovery_volatility","reference_configuration.parameter_revision_fence","reference_configuration.parameter_schema_version","reference_configuration.parameter_set","reference_configuration.parameter_set_audit","reference_configuration.parameter_set_version","reference_configuration.parameter_startup_report","reference_configuration.parameter_startup_run","reference_configuration.parameter_strategy_option_chain","reference_configuration.parameter_strategy_option_chain_bias_rows","reference_configuration.parameter_strategy_option_chain_bias_rows_call_delta","reference_configuration.parameter_strategy_option_chain_bias_rows_call_wing_widths","reference_configuration.parameter_strategy_option_chain_bias_rows_put_delta","reference_configuration.parameter_strategy_option_chain_bias_rows_put_wing_widths","reference_configuration.parameter_value_version","reference_configuration.parameter_vertical_spread_market_selection","reference_configuration.parameter_vertical_spread_market_selection_symbols","reference_configuration.regime_discovery_parameter_set","reference_configuration.risk_management_parameter_set","reference_configuration.strategy_capability_requirement","reference_configuration.strategy_catalog_identity","reference_configuration.strategy_catalog_version","reference_configuration.strategy_deployment_catalog_parameter_binding","reference_configuration.strategy_deployment_parameter_binding","reference_configuration.strategy_deployment_product","reference_configuration.strategy_deployment_structure_variant","reference_configuration.strategy_family_membership","reference_configuration.strategy_position_risk_parameter_set","reference_configuration.strategy_structure_assignment","reference_configuration.structure_expiry_group","reference_configuration.structure_leg_definition","reference_configuration.structure_variant_leg_rule","reference_configuration.trade_selection_parameter_set","reference_configuration.volatility_series_definition","securities.futures_contract","securities.futures_contract_by_symbol","securities.futures_contract_rollover","securities.futures_option_contract","securities.futures_option_contract_by_symbol","securities.option_contract_expiry_calendar","securities.option_contract_expiry_calendar_state","securities.option_pricing_reference_bundle","securities.securities_reference_identity","securities.securities_reference_version"};
 static PreparationMetadataPolicy()
 {
  declared.Remove("reference_configuration.");declared.Add("public.command_log");
  // The owning fixed compiled schema expands generated Daily child tables; no database discovery grants membership.
  var method=typeof(TomasAI.IFM.Application.Storage.ConfigurationDb.Schema.ConfigurationSchemaDb).GetMethod("GetDefinitions",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
  var definitions=(TomasAI.IFM.Framework.Storage.SchemaDb.SchemaObjectDefinition[])method.Invoke(null,[false])!;
  foreach(var definition in definitions)foreach(System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(definition.CreateStatement,@"CREATE\s+TABLE\s+IF\s+NOT\s+EXISTS\s+([A-Za-z_][A-Za-z0-9_.]*)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
  {var table=m.Groups[1].Value;if(!table.EndsWith('.'))declared.Add(table.Contains('.')?table:"public."+table);}
 }
 static readonly Type[] types=[typeof(EsDailySessionStateSnapshottedEvent),typeof(EsDailySessionHistoryCompletedEvent),typeof(EsDailyHistoryStateSnapshottedEvent),typeof(EsDailyGuardCalibratedEvent),typeof(EsDailyDeploymentStateSnapshottedEvent),typeof(ParameterSetCreatedEvent),typeof(ParameterSetDraftSavedEvent),typeof(ParameterSetVersionPublishedEvent),typeof(ParameterSetStateSnapshottedEvent),typeof(ParameterAssignmentCreatedEvent),typeof(ParameterAssignmentChangedEvent),typeof(ParameterAssignmentStateSnapshottedEvent),typeof(StrategyCatalogSourceEvent),typeof(InstrumentDefinitionCatalogPublishedEvent)];
 // Original normal parameter owner persists its exact compatibility assembly name; only
 // declared parameter DTOs share this wire identity, proved by the actual committed source.
 static string WireName(Type t)=>((IEvent)Activator.CreateInstance(t)!).EventName;
 static bool MatchesWireType(Type t,string name)=>name==t.FullName||name==t.AssemblyQualifiedName||
  (typeof(IParameterSetFact).IsAssignableFrom(t)||t==typeof(ParameterSetStateSnapshottedEvent)||t==typeof(ParameterAssignmentCreatedEvent)||t==typeof(ParameterAssignmentChangedEvent)||t==typeof(ParameterAssignmentStateSnapshottedEvent))&&name==t.Namespace+"."+WireName(t)+", TomasAI.IFM.Domain.Reference.Shared, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null";
 static readonly Dictionary<string,string> commands=BuildCommands();
 static Dictionary<string,string> BuildCommands()
 {
  Type[] ordinary=[typeof(ImportEsDailyArchiveSessionCommand),typeof(AcceptEsDailyHistorySessionCommand),typeof(CalculateEsDailyGuardCommand),typeof(BeginEsDailyDeploymentCommand),typeof(AdvanceEsDailyDeploymentCommand),typeof(ResumeEsDailyDeploymentCommand),typeof(CreateParameterSetCommand),typeof(SaveParameterDraftCommand),typeof(PublishParameterVersionCommand),typeof(AssignParameterVersionCommand),typeof(StrategyCatalogCommand)];
  return ordinary.Concat(typeof(StrategyCatalogLifecycleCommand).Assembly.GetTypes().Where(t=>!t.IsAbstract&&t.IsSubclassOf(typeof(StrategyCatalogLifecycleCommand)))).Select(t=>(ICommand)Activator.CreateInstance(t)!).ToDictionary(c=>c.CommandName,c=>c.RouteTo.ToString(),StringComparer.Ordinal);
 }
 static readonly HashSet<string> source=new(StringComparer.Ordinal){"public.event_log","public.event_name_id","public.event_stream_id","public.event_projector_outbox","public.event_projector_state","public.event_projector_stream_checkpoint","public.business_subscription_projection_receipt","public.event_aggregate_checkpoint"};
 static readonly HashSet<string> reference=new(StringComparer.Ordinal){"reference.instrument_definition","reference.instrument_definition_product","reference.instrument_definition_selection","reference.instrument_definition_selection_status","reference.instrument_definition_snapshot","reference.product_description","securities.futures_contract","securities.futures_contract_by_symbol","securities.futures_contract_rollover","securities.securities_reference_identity","securities.securities_reference_version"};
 public static string[] DeclaredTables()=>declared.Order(StringComparer.Ordinal).ToArray();
 public static bool IsDeclaredTable(string name)=>declared.Contains(name);
 public static bool IsMetadataRow(string table,JsonElement row,Guid run,long generation)
 {
  if(run==Guid.Empty||generation<=0||row.ValueKind!=JsonValueKind.Object||!declared.Contains(table))return false;
  if(table=="public.command_log")return row.TryGetProperty("actorname",out var actor)&&row.TryGetProperty("commandname",out var command)&&commands.TryGetValue(command.GetString()??"",out var context)&&actor.GetString()==context;

  if(table=="public.event_name_id")return row.TryGetProperty("eventtypename",out var n)&&row.TryGetProperty("eventname",out var shortName)&&types.Any(t=>MatchesWireType(t,n.GetString()??"")&&shortName.GetString()==WireName(t));
  // Every event row is independently decoded and checked against the joined stream/catalog below.
  if(source.Contains(table))return true;
  if(table=="reference.trade_strategy_symbol")return row.TryGetProperty("family",out var family)&&family.TryGetInt32(out var f)&&f==1&&row.TryGetProperty("exchange",out var exchange)&&exchange.GetString()=="XCME"&&row.TryGetProperty("symbol",out var symbol)&&symbol.GetString()=="ES"&&row.TryGetProperty("currency",out var currency)&&currency.GetString()=="USD"&&row.TryGetProperty("id",out var id)&&id.TryGetInt32(out var key)&&key>0;
  if(table.StartsWith("reference_configuration.",StringComparison.Ordinal))return true;
  return reference.Contains(table);
 }
 public static bool IsAllowedEvent(long version,long revision,string type,byte[] payload,string stream)
 {
  if(version<1||revision<1||payload.Length is <1 or >4194304||string.IsNullOrWhiteSpace(stream)||stream.Length>2048)return false;
  var actual=types.SingleOrDefault(t=>MatchesWireType(t,type));if(actual is null)return false;
  try
  {
   var method=typeof(PreparationMetadataPolicy).GetMethod(nameof(Decode),System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!.MakeGenericMethod(actual);
   var e=(IEvent)method.Invoke(null,[version,payload])!;if(e.Id==Guid.Empty&&e is not IParameterSetFact&&e is not ParameterAssignmentChangedEvent||e.CommandId==Guid.Empty||!HasOwningAssociation(e,revision,stream))return false;
   return e switch
   {
    EsDailySessionStateSnapshottedEvent x=>x.NewDecisionIds.Length==0&&x.Definition is{Completed:true,ArchiveImport:not null} d&&d.Decisions.Length==0&&d.CapacityDecisionId is null&&d.Settlements.Length==0,
    EsDailySessionHistoryCompletedEvent x=>x.EntityId.ScopeId!=Guid.Empty,
    EsDailyHistoryStateSnapshottedEvent x=>x.EntityId.ScopeId!=Guid.Empty,
    EsDailyGuardCalibratedEvent x=>x.EntityId.ScopeId!=Guid.Empty,
    EsDailyDeploymentStateSnapshottedEvent x=>x.Definition.Receipt.Phase is not EsDailyDeploymentPhase.Activated,
    _=>true
   };
  }
  catch(Exception e)when(e is not OutOfMemoryException and not StackOverflowException){return false;}
 }
 // Empty AggregateId is an owning normal DTO convention, never a blanket exemption.
 static bool HasOwningAssociation(IEvent e,long revision,string stream)
 {
  bool Subject(string actor,string verb,string entity)=>e.Subject==new ActorSubject(ActorType.Event,actor,verb,entity);
  bool Command(string actor,string entity)=>e.AggregateId==""&&stream==new ActorSubject(ActorType.Command,actor,"",entity).StreamId;
  return e switch
  {
   EsDailySessionStateSnapshottedEvent x=>x.EntityId.ScopeId!=Guid.Empty&&Command(ActivateEsDailySessionCommand.Actor,x.EntityId.Format())&&Subject(EsDailySessionStateSnapshottedEvent.Actor,EsDailySessionStateSnapshottedEvent.Verb,x.EntityId.Format())&&x.Definition is{} d&&d.Id==x.EntityId&&d.Revision==revision,
   EsDailySessionHistoryCompletedEvent x=>x.EntityId.ScopeId!=Guid.Empty&&Command(ActivateEsDailySessionCommand.Actor,x.EntityId.Format())&&Subject(EsDailySessionHistoryCompletedEvent.Actor,EsDailySessionHistoryCompletedEvent.Verb,x.EntityId.Format())&&x.Summary.Date==x.EntityId.Date&&x.Summary.Contract==x.EntityId.Contract&&x.Summary.SourceLineage==x.EntityId.SourceLineage,
   EsDailyHistoryStateSnapshottedEvent x=>x.EntityId.IsValid&&Command(AcceptEsDailyHistorySessionCommand.Actor,x.EntityId.Format())&&Subject(EsDailyHistoryStateSnapshottedEvent.Actor,EsDailyHistoryStateSnapshottedEvent.Verb,x.EntityId.Format())&&x.Definition is{} d&&d.Id==x.EntityId&&d.Revision==revision,
   EsDailyGuardCalibratedEvent x=>x.EntityId.IsValid&&Command(CalculateEsDailyGuardCommand.Actor,x.EntityId.Format())&&Subject(EsDailyGuardCalibratedEvent.Actor,EsDailyGuardCalibratedEvent.Verb,x.EntityId.Format())&&x.Calibration is{Id:var id,HistoryRevision:>0}&&id!=Guid.Empty,
   EsDailyDeploymentStateSnapshottedEvent x=>x.EntityId.Value!=Guid.Empty&&Command(BeginEsDailyDeploymentCommand.Actor,x.EntityId.Format())&&Subject(EsDailyDeploymentStateSnapshottedEvent.Actor,EsDailyDeploymentStateSnapshottedEvent.Verb,x.EntityId.Format())&&x.Definition is{} d&&d.Id==x.EntityId&&d.Revision==revision,
   InstrumentDefinitionCatalogPublishedEvent x=>stream=="Command.InstrumentDefinitionCatalog.Publish"&&x.AggregateId==stream&&Subject("InstrumentDefinitionCatalogEvent","Published","current")&&x.RecordCount>0&&x.Datasets is{Length:>0}&&x.Datasets.All(d=>!string.IsNullOrWhiteSpace(d))&&x.CompletedUtc!=default,
   StrategyCatalogSourceEvent x=>CatalogAssociation(x,stream),
   IParameterSetFact x=>x.EntityId.SetId!=Guid.Empty&&Command("ParameterSetCommand",x.EntityId.Format())&&Subject("ParameterSet",x.EventName.Replace("Event","",StringComparison.Ordinal),x.EntityId.Format())&&x.ReadVersion().Reference.SetId==x.EntityId.SetId,
   ParameterSetStateSnapshottedEvent x=>x.OwnerId!=Guid.Empty&&Command("ParameterSetCommand",x.OwnerId.ToString("N"))&&Subject("ParameterSetEvent","StateSnapshotted",x.OwnerId.ToString("N"))&&x.Versions is{Count:>0}&&x.Versions.Values.All(v=>v.Reference.SetId==x.OwnerId),
   ParameterAssignmentChangedEvent x=>x.EntityId.AssignmentId!=Guid.Empty&&Command("ParameterAssignmentCommand",x.EntityId.Format())&&Subject("ParameterAssignment",x.EventName.Replace("Event","",StringComparison.Ordinal),x.EntityId.Format())&&x.ReadAssignment().AssignmentId==x.EntityId.AssignmentId,
   ParameterAssignmentStateSnapshottedEvent x=>x.OwnerId!=Guid.Empty&&Command("ParameterAssignmentCommand",x.OwnerId.ToString("N"))&&Subject("ParameterAssignmentEvent","StateSnapshotted",x.OwnerId.ToString("N"))&&x.Assignment?.AssignmentId==x.OwnerId,
   _=>false
  };
 }
 static bool CatalogAssociation(StrategyCatalogSourceEvent e,string stream)
 {
  var address=StrategyCatalogLifecycleCommand.Address(e.ReadAfterVersion().Definition.Key).Format();
  return !e.IsBaseline&&e.EntityId.Format()==address&&e.AggregateId==address&&stream=="StrategyCatalog."+address&&e.Subject.ActorType==ActorType.Event&&e.Subject.Name=="StrategyCatalogEvent"&&e.Subject.EntityId==address&&e.Subject.Verb is "SaveDraft" or "Publish";
 }
 static IEvent Decode<T>(long version,byte[] payload)where T:class,IEvent=>EventLogMessagePackCodec.Shared.DeserializeBounded<T>(version,payload,4194304,8388608,64,_=>{});
 public static bool IsAllowedSequence(string name,long start,long inc,long last,bool called)
 {
  if(start!=1||last<1||inc<1)return false;
  // Checked-in normal schema identifiers; unused financial allocation sequences must stay untouched.
  if(name is "public.event_log_eventversion_seq" or "public.event_name_id_eventnameid_seq" or "public.entity_type_id_entitytypeid_seq")return inc==1;
  if(name=="public.reference_tradestrategysymbolid")return inc==TomasAI.IFM.Framework.SequenceId.SequenceIdSettings.AllocationSize&&last==1;
  if(name=="reference_configuration.lookup_definition_id_seq")return inc==1&&(last==1&&!called||last==12&&called);
  if(name=="public.futures_iti_input_journal_input_id_seq")return inc==1&&last==1&&!called;
  return Enum.GetNames<TomasAI.IFM.Shared.Identity.SequenceName>().Any(n=>name=="public."+n.ToLowerInvariant())&&inc==TomasAI.IFM.Framework.SequenceId.SequenceIdSettings.AllocationSize&&last==1&&!called;
 }
}
