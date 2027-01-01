using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed record BacktestingPreparedEditorField(string Name,string ValueType,string Units,string? DefaultValue,string? Minimum,string? Maximum,string Consumer,string PreparationImpact,bool Editable,string? ReadOnlyReason=null,string? Strategy=null);
public sealed record BacktestingPreparedEditorTrustedInput(string Id,string? SourceId,ImmutableArray<DateOnly> CoveredDates,bool CoverageKnown,BacktestingPreparedRangeDefinition? DefaultDefinition=null);
public interface IBacktestingPreparedEditorInputCatalog { IReadOnlyList<BacktestingPreparedEditorTrustedInput> Describe(); }
public sealed record BacktestingPreparedEditorCatalog(BacktestingPreparedStoreSelection? Selected,IReadOnlyList<BacktestingPreparedSavedConfiguration> Profiles,BacktestingPreparedRangeDefinition? DefaultDefinition,ImmutableArray<BacktestingPreparedEditorTrustedInput> TrustedInputs,ImmutableArray<BacktestingPreparedEditorField> Fields,bool CanCreate,string? UnavailableReason=null);
public sealed record BacktestingPreparedEditorImpact(string Action,bool RequiresPreparation,bool CanApply,long ProposedRevision,bool SelectedSessionCovered,string? Reason=null);
public sealed partial class BacktestingPreparedConfigurationCoordinator
{
 public async Task<BacktestingPreparedEditorCatalog> EditorAsync(CancellationToken token)
 {
  await gate.WaitAsync(token).ConfigureAwait(false);try{using var change=resident.AcquireConfigurationChange();
  var profiles=await store.ListAsync(token).ConfigureAwait(false);var selected=await store.LoadSelectedAsync(token).ConfigureAwait(false);
  var inputs=preparers.OfType<IBacktestingPreparedEditorInputCatalog>().SelectMany(x=>x.Describe()).OrderBy(x=>x.Id,StringComparer.Ordinal).ToImmutableArray();
  var definition=selected?.Configuration.Definition??profiles.LastOrDefault()?.Definition??inputs.FirstOrDefault(x=>x.DefaultDefinition is not null)?.DefaultDefinition;
  var coveredDefaults=inputs.Where(x=>x.SourceId==definition?.SourceId).SelectMany(x=>x.CoveredDates).Distinct().ToArray();
  DateOnly? defaultSession=selected?.Configuration.SelectedSessionDate??(coveredDefaults.Length==1?coveredDefaults[0]:null);
  var savedCoverage=selected is null?null:await SavedPayloadAsync(selected.Configuration,selected.Configuration.SelectedSessionDate,token).ConfigureAwait(false);
  var fields=ImmutableArray.CreateBuilder<BacktestingPreparedEditorField>();
  fields.Add(new("Name","string","text",definition?.Name,"1","256","BacktestingPreparedRangeDefinition.Name","MetadataOnly",true));
  fields.Add(new("StartDate","date","session date",definition?.StartDate.ToString("yyyy-MM-dd"),null,null,"BacktestingPreparedConfigurationCoordinator.ApplyAsync","AffectedSessions",true));
  fields.Add(new("EndDateInclusive","date","session date",definition?.EndDateInclusive.ToString("yyyy-MM-dd"),null,null,"BacktestingPreparedConfigurationCoordinator.ApplyAsync","AffectedSessions",true));
  fields.Add(new("SourceId","string","installed source ID",definition?.SourceId,null,null,"BacktestingPreparedConfigurationValidation.Payload.SourceBinding","ExplicitPreparation",true));
  fields.Add(new("SelectedSessionDate","date","prepared date",defaultSession?.ToString("yyyy-MM-dd"),null,null,"BacktestingPreparedResidentLoader.SelectAsync","SelectionOnly",true));
  fields.Add(new("SelectedStrategies","strategy[]","covered strategy IDs",string.Join(",",selected?.Configuration.SelectedStrategies??BacktestingPreparedConfigurationValidation.DefaultSelectedStrategies),null,null,"ResidentPreparedSourceView.Read -> per-run selected Configuration.Enabled","SelectionOnly",true));
  foreach(var strategy in BacktestingPreparedConfigurationValidation.Strategies)
  {
   var settings=definition?.Strategies.SingleOrDefault(x=>x.Strategy==strategy);
   var qualified=profiles.Where(x=>x.Definition.ProfileId==definition?.ProfileId&&x.Definition.SourceId==definition?.SourceId).OrderBy(x=>x.Definition.Revision).FirstOrDefault()?.Definition.Strategies.Single(x=>x.Strategy==strategy)??settings;
   var savedBinding=savedCoverage?.StrategyBindings.SingleOrDefault(x=>x.Strategy==strategy);
   var minimum=savedBinding is null?qualified?.Window.StartInclusive:LocalTime(savedBinding.PreparedWindowStartNs??savedBinding.WindowStartNs,settings!.Window.TimeZone);
   var maximum=savedBinding is null?qualified?.Window.EndExclusive:LocalTime(savedBinding.PreparedWindowEndNs??savedBinding.WindowEndNs,settings!.Window.TimeZone);
   fields.Add(new("Strategies.Enabled","boolean","enabled",settings?.Enabled.ToString().ToLowerInvariant(),"false","true","ResidentPreparedSourceView.Read -> Configuration.Enabled -> EsDailySnapshotStages.Regime","BindingsOnly",true,null,strategy));
   fields.Add(new("Strategies.Window.StartInclusive","time","exchange local time",settings?.Window.StartInclusive.ToString("HH:mm:ss"),minimum?.ToString("HH:mm:ss"),maximum?.ToString("HH:mm:ss"),"ResidentPreparedSourceView.InstrumentAt -> InstrumentSession.Windows -> EsDailySnapshotStages.Regime","BindingsOnlyWithinPreparedCoverage",true,null,strategy));
   fields.Add(new("Strategies.Window.EndExclusive","time","exchange local time",settings?.Window.EndExclusive.ToString("HH:mm:ss"),minimum?.ToString("HH:mm:ss"),maximum?.ToString("HH:mm:ss"),"ResidentPreparedSourceView.InstrumentAt -> InstrumentSession.Windows -> EsDailySnapshotStages.Regime","BindingsOnlyWithinPreparedCoverage",true,null,strategy));
   fields.Add(new("Strategies.Window.TimeZone","string","IANA timezone",settings?.Window.TimeZone,null,null,"Prepared.Calendar.TimeZone + WindowNs","ReadOnly",false,"Timezone changes need a separately qualified calendar/source import.",strategy));
   fields.Add(new("Strategies.Parameters","parameters","declared units",null,null,null,"No editable parameter binding installed","ReadOnly",false,"Strategy rule/calibration parameters remain source-controlled; editing labels is unsupported.",strategy));
  }
  fields.Add(new("Limits.MaximumResultBytes","integer","bytes",definition?.Limits.MaximumResultBytes.ToString(),"1","16777216","BacktestingPreparedResidentLoader.Stage -> BacktestingResidentResultBuffer","BindingsOnly",true));
  fields.Add(new("Limits.MaximumPreparedBytes","integer","bytes",definition?.Limits.MaximumPreparedBytes.ToString(),"1",BacktestingPreparedLimits.MaximumSupportedPreparedBytes.ToString(System.Globalization.CultureInfo.InvariantCulture),"Payload validation and loader byte bound","ReadOnly",false,"Prepared input safety limit; no editor binding."));
  fields.Add(new("Limits.MaximumReplayRows","integer","rows",definition?.Limits.MaximumReplayRows.ToString(),"1",(definition?.PayloadContractVersion==2?BacktestingPreparedCausalSource.MaximumTrades:4096).ToString(System.Globalization.CultureInfo.InvariantCulture),"Payload validation replay-row bound","ReadOnly",false,"Prepared input safety limit; no editor binding."));
  fields.Add(new("FaultInputs","fault declarations","source-defined",null,null,null,"Resident runner does not implement editable fault injection","ReadOnly",false,"Existing declarations are visible; no editor fault designer or runtime binding."));
  return new(selected,profiles,definition,inputs,fields.ToImmutable(),definition is not null&&inputs.Length>0,definition is null?"BACKTEST.PREPARED.INSTALLED_DEFAULT_DEFINITION_REQUIRED":inputs.Length==0?"BACKTEST.PREPARED.PREPARER_NOT_CONFIGURED":null);
  }finally{gate.Release();}
 }
 public async Task<BacktestingPreparedEditorImpact> ImpactAsync(BacktestingPreparedDraft draft,CancellationToken token)
 {
  await gate.WaitAsync(token).ConfigureAwait(false);try
  {
   using var change=resident.AcquireConfigurationChange();
   BacktestingPreparedConfigurationValidation.Definition(draft.Definition);
   var current=await store.LoadSelectedAsync(token).ConfigureAwait(false);
   if((current?.SelectionVersion??0)!=draft.ExpectedSelectionVersion)return new("Conflict",false,false,draft.Definition.Revision,false,"BACKTEST.PREPARED.SELECTION_CONFLICT");
   var all=await store.ListAsync(token).ConfigureAwait(false);var previous=all.Where(x=>x.Definition.ProfileId==draft.Definition.ProfileId).OrderByDescending(x=>x.Definition.Revision).FirstOrDefault();
   RequireSupportedEdits(previous?.Definition,draft.Definition);
   var settingsUnchanged=previous is not null&&Same(previous.Definition with{Name=draft.Definition.Name,Revision=draft.Definition.Revision,StartDate=draft.Definition.StartDate,EndDateInclusive=draft.Definition.EndDateInclusive},draft.Definition);
   var metadata=settingsUnchanged&&previous!.Definition.StartDate==draft.Definition.StartDate&&previous.Definition.EndDateInclusive==draft.Definition.EndDateInclusive;
   var revision=previous is null?1:metadata?previous.Definition.Revision:previous.Definition.Revision+1;
   var selectedStrategies=draft.SelectedStrategies.IsDefaultOrEmpty?BacktestingPreparedConfigurationValidation.DefaultSelectedStrategies:draft.SelectedStrategies;
   var covered=previous?.Sessions.Any(x=>x.SessionDate==draft.SelectedSessionDate&&selectedStrategies.All(x.CoveredStrategies.Contains))??false;
   if(metadata)return new(Same(previous!,previous! with{Definition=draft.Definition,SelectedSessionDate=draft.SelectedSessionDate,SelectedStrategies=selectedStrategies})?"NoOp":"MetadataOnly",false,covered,revision,covered,covered?null:"BACKTEST.PREPARED.SESSION_NOT_PREPARED");
   if(previous is not null&&BindingsOnly(previous.Definition,draft.Definition))
   {await RequireWindowCoverageAsync(previous,draft.Definition,token).ConfigureAwait(false);return new("BindingsOnly",false,covered,revision,covered);}
   var needs=previous is null||!settingsUnchanged||Enumerable.Range(draft.Definition.StartDate.DayNumber,draft.Definition.EndDateInclusive.DayNumber-draft.Definition.StartDate.DayNumber+1).Any(n=>!previous.Sessions.Any(x=>x.SessionDate.DayNumber==n));
   return new(needs?"Prepared":"CoveredRangeOnly",needs,true,revision,covered,needs?"Explicit Apply and Prepare is required.":null);
  }
  catch(BacktestingControlFailure error){return new("Unsupported",false,false,draft.Definition.Revision,false,error.Message);}
  finally{gate.Release();}
 }
 async Task<BacktestingPreparedSessionPayload> SavedPayloadAsync(BacktestingPreparedSavedConfiguration config,DateOnly date,CancellationToken token)
 {
  var cached=loader?.Current;
  return cached is not null&&cached.ProfileId==config.Definition.ProfileId&&cached.Revision==config.Definition.Revision&&cached.SessionDate==date?cached.Payload:await store.LoadSessionAsync(config.Definition.ProfileId,config.Definition.Revision,date,token).ConfigureAwait(false);
 }
 async Task RequireWindowCoverageAsync(BacktestingPreparedSavedConfiguration previous,BacktestingPreparedRangeDefinition next,CancellationToken token)
 {
  if(next.Strategies.All(s=>s.Window==previous.Definition.Strategies.Single(x=>x.Strategy==s.Strategy).Window))return;
  foreach(var reference in previous.Sessions)
  {
   var payload=await SavedPayloadAsync(previous,reference.SessionDate,token).ConfigureAwait(false);
   foreach(var binding in payload.StrategyBindings)
   {
    var window=next.Strategies.Single(x=>x.Strategy==binding.Strategy).Window;
    var start=BacktestingPreparedConfigurationValidation.WindowNs(payload.SessionDate,window.StartInclusive,window.TimeZone);var end=BacktestingPreparedConfigurationValidation.WindowNs(payload.SessionDate,window.EndExclusive,window.TimeZone);
    BacktestingPreparedConfigurationValidation.Require(start>=(binding.PreparedWindowStartNs??binding.WindowStartNs)&&end<=(binding.PreparedWindowEndNs??binding.WindowEndNs),"WINDOW_OUTSIDE_PREPARED_COVERAGE");
   }
  }
 }
 static TimeOnly LocalTime(long ns,string zone)=>TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(new DateTime(checked(DateTime.UnixEpoch.Ticks+ns/100),DateTimeKind.Utc),TimeZoneInfo.FindSystemTimeZoneById(zone)));
 static void RequireSupportedEdits(BacktestingPreparedRangeDefinition? previous,BacktestingPreparedRangeDefinition next)
 {
  if(previous is null)return;
  foreach(var s in next.Strategies){var old=previous.Strategies.Single(x=>x.Strategy==s.Strategy);BacktestingPreparedConfigurationValidation.Require(Same(old.Parameters,s.Parameters),"PARAMETER_EDIT_NOT_BOUND");BacktestingPreparedConfigurationValidation.Require(old.Window.TimeZone==s.Window.TimeZone,"TIMEZONE_EDIT_NOT_BOUND");}
  BacktestingPreparedConfigurationValidation.Require(previous.Limits.MaximumPreparedBytes==next.Limits.MaximumPreparedBytes&&previous.Limits.MaximumReplayRows==next.Limits.MaximumReplayRows,"INPUT_LIMIT_EDIT_NOT_BOUND");
 }

}

