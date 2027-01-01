using System.Collections.Immutable;
using System.Text.Json;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingPreparedConfigurationCoordinator(IBacktestingPreparedStore store,BacktestingResidentSession resident,IEnumerable<IBacktestingPreparedInputPreparer> preparers,BacktestingPreparedResidentLoader? loader=null)
{
 readonly SemaphoreSlim gate=new(1,1);
 public Task<IReadOnlyList<BacktestingPreparedSavedConfiguration>> ListAsync(CancellationToken token)=>store.ListAsync(token);
 public Task<BacktestingPreparedStoreSelection?> SelectedAsync(CancellationToken token)=>store.LoadSelectedAsync(token);
 public async Task<BacktestingPreparedStoreSelection> SelectAsync(long expected,Guid profile,long revision,DateOnly session,ImmutableArray<string> strategies,CancellationToken token)
 {await gate.WaitAsync(token).ConfigureAwait(false);try{if(loader is not null)return await loader.SelectAsync(expected,profile,revision,session,strategies,token).ConfigureAwait(false);using var change=resident.AcquireConfigurationChange();return await store.SelectAsync(expected,profile,revision,session,strategies,token).ConfigureAwait(false);}finally{gate.Release();}}
 public async Task<BacktestingPreparedApplyResult> ApplyAsync(BacktestingPreparedDraft draft,bool prepare,CancellationToken token)
 {
  await gate.WaitAsync(token).ConfigureAwait(false);try
  {
   using var change=resident.AcquireConfigurationChange();BacktestingPreparedConfigurationValidation.Definition(draft.Definition);
   var selected=await store.LoadSelectedAsync(token).ConfigureAwait(false);
   if((selected?.SelectionVersion??0)!=draft.ExpectedSelectionVersion)throw new BacktestingControlFailure(409,"BACKTEST.PREPARED.SELECTION_CONFLICT");
   var all=await store.ListAsync(token).ConfigureAwait(false);
   var previous=all.Where(x=>x.Definition.ProfileId==draft.Definition.ProfileId).OrderByDescending(x=>x.Definition.Revision).FirstOrDefault();
   RequireSupportedEdits(previous?.Definition,draft.Definition);
   var settingsUnchanged=previous is not null&&Same(previous.Definition with{Name=draft.Definition.Name,Revision=draft.Definition.Revision,StartDate=draft.Definition.StartDate,EndDateInclusive=draft.Definition.EndDateInclusive},draft.Definition);
   var metadataOnly=settingsUnchanged&&previous!.Definition.StartDate==draft.Definition.StartDate&&previous.Definition.EndDateInclusive==draft.Definition.EndDateInclusive;
   var expectedRevision=previous is null?1:metadataOnly?previous.Definition.Revision:previous.Definition.Revision+1;
   BacktestingPreparedConfigurationValidation.Require(draft.Definition.Revision==expectedRevision,"REVISION_INVALID");
   var selection=draft.SelectedStrategies.IsDefaultOrEmpty?BacktestingPreparedConfigurationValidation.DefaultSelectedStrategies:draft.SelectedStrategies;
   if(metadataOnly)
   {
    if(prepare&&!string.IsNullOrWhiteSpace(draft.TrustedInputId))throw new BacktestingControlFailure(409,"BACKTEST.PREPARED.USE_NEW_PROFILE_FOR_INPUT_UPGRADE");
    var config=previous! with{Definition=draft.Definition,SelectedSessionDate=draft.SelectedSessionDate,SelectedStrategies=selection};
    BacktestingPreparedConfigurationValidation.Selection(config,draft.SelectedSessionDate,selection);
    return new(Same(previous!,config)?"NoOp":"MetadataOnly",await CommitAsync(draft.ExpectedSelectionVersion,config,[],token).ConfigureAwait(false),0);
   }
   if(previous is not null&&BindingsOnly(previous.Definition,draft.Definition))
   {
    if(Same(previous.Definition.Strategies,draft.Definition.Strategies))
    {var unchanged=previous with{Definition=draft.Definition,SelectedSessionDate=draft.SelectedSessionDate,SelectedStrategies=selection};BacktestingPreparedConfigurationValidation.Selection(unchanged,draft.SelectedSessionDate,selection);return new("BindingsOnly",await CommitAsync(draft.ExpectedSelectionVersion,unchanged,[],token).ConfigureAwait(false),0);}

    var updated=ImmutableArray.CreateBuilder<BacktestingPreparedSessionPayload>();
    foreach(var reference in previous.Sessions)
    {
     var payload=await store.LoadSessionAsync(previous.Definition.ProfileId,previous.Definition.Revision,reference.SessionDate,token).ConfigureAwait(false);
     var next=BacktestingPreparedEditorBindings.Apply(payload,draft.Definition);BacktestingPreparedConfigurationValidation.Payload(next,draft.Definition);updated.Add(next);
    }
    var payloadsOnly=updated.ToImmutable();var refsOnly=payloadsOnly.Select(p=>new BacktestingPreparedSessionReference(p.SessionDate,BacktestingPreparedConfigurationValidation.PayloadSha256(p),p.StrategyBindings.Select(x=>x.Strategy).ToImmutableArray())).ToImmutableArray();
    var config=new BacktestingPreparedSavedConfiguration(draft.Definition,refsOnly,draft.SelectedSessionDate,selection);BacktestingPreparedConfigurationValidation.Selection(config,draft.SelectedSessionDate,selection);
    return new("BindingsOnly",await CommitAsync(draft.ExpectedSelectionVersion,config,payloadsOnly,token).ConfigureAwait(false),0);
   }
   var retained=settingsUnchanged?previous!.Sessions.Where(x=>x.SessionDate>=draft.Definition.StartDate&&x.SessionDate<=draft.Definition.EndDateInclusive).ToImmutableArray():[];
   var dates=Enumerable.Range(draft.Definition.StartDate.DayNumber,draft.Definition.EndDateInclusive.DayNumber-draft.Definition.StartDate.DayNumber+1).Select(DateOnly.FromDayNumber).Where(x=>!retained.Any(r=>r.SessionDate==x)).ToImmutableArray();
   ImmutableArray<BacktestingPreparedSessionPayload> payloads=[];
   if(!dates.IsEmpty)
   {
    if(!prepare)throw new BacktestingControlFailure(409,"BACKTEST.PREPARED.EXPLICIT_PREPARATION_REQUIRED");
    if(string.IsNullOrWhiteSpace(draft.TrustedInputId))throw BacktestingPreparedConfigurationValidation.Failure("TRUSTED_INPUT_REQUIRED");
    var preparer=preparers.SingleOrDefault()??throw new BacktestingControlFailure(503,"BACKTEST.PREPARED.PREPARER_NOT_CONFIGURED");
    payloads=await preparer.PrepareAsync(new(draft.Definition,dates,draft.TrustedInputId),token).ConfigureAwait(false);
   }
   BacktestingPreparedConfigurationValidation.Require(!payloads.IsDefault&&payloads.Select(x=>x.SessionDate).Distinct().Count()==payloads.Length,"PREPARER_PAYLOAD_DUPLICATE");
   foreach(var p in payloads){BacktestingPreparedConfigurationValidation.Require(dates.Contains(p.SessionDate),"PREPARER_UNREQUESTED_SESSION");BacktestingPreparedConfigurationValidation.Payload(p,draft.Definition);}
   var refs=retained.AddRange(payloads.Select(p=>new BacktestingPreparedSessionReference(p.SessionDate,BacktestingPreparedConfigurationValidation.PayloadSha256(p),p.StrategyBindings.Select(x=>x.Strategy).ToImmutableArray()))).OrderBy(x=>x.SessionDate).ToImmutableArray();
   var saved=new BacktestingPreparedSavedConfiguration(draft.Definition,refs,draft.SelectedSessionDate,selection);
   BacktestingPreparedConfigurationValidation.Selection(saved,draft.SelectedSessionDate,selection);
   return new("Prepared",await CommitAsync(draft.ExpectedSelectionVersion,saved,payloads,token).ConfigureAwait(false),payloads.Length);
  }finally{gate.Release();}
 }
 async Task<BacktestingPreparedStoreSelection> CommitAsync(long expected,BacktestingPreparedSavedConfiguration configuration,ImmutableArray<BacktestingPreparedSessionPayload> payloads,CancellationToken token)
 {try{var committed=await store.SaveCompletedAsync(expected,configuration,payloads,token).ConfigureAwait(false);loader?.SavedSelectionChanged(committed);return committed;}catch(BacktestingControlFailure error)when(error.Message=="BACKTEST.SETUP.SAVE_OUTCOME_UNKNOWN_CHECK_SAVED_SELECTION"){loader?.SavedSelectionOutcomeUnknown();throw;}}
 static bool Same<T>(T a,T b)=>JsonSerializer.Serialize(a,BacktestingPreparedConfigurationValidation.Json)==JsonSerializer.Serialize(b,BacktestingPreparedConfigurationValidation.Json);
 static bool BindingsOnly(BacktestingPreparedRangeDefinition old,BacktestingPreparedRangeDefinition next)
 {
  if(old.SourceId!=next.SourceId||old.StartDate!=next.StartDate||old.EndDateInclusive!=next.EndDateInclusive||old.PayloadContractVersion!=next.PayloadContractVersion||old.Limits.MaximumPreparedBytes!=next.Limits.MaximumPreparedBytes||old.Limits.MaximumReplayRows!=next.Limits.MaximumReplayRows)return false;
  return next.Strategies.All(s=>{var p=old.Strategies.Single(x=>x.Strategy==s.Strategy);return Same(p.Parameters,s.Parameters)&&p.Window.TimeZone==s.Window.TimeZone;});
 }
}
