using System.Collections.Immutable;
using System.Diagnostics;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Load-only ownership. No preparer, schema installer, source/archive reader or hash calculator.</summary>
public sealed class BacktestingPreparedResidentLoader(BacktestingResidentSession resident,IEnumerable<IBacktestingPreparedStore> stores,IEnumerable<IBacktestingPreparedResidentRunnerFactory>? runnerFactories=null)
{
 readonly SemaphoreSlim gate=new(1,1);readonly object view=new();readonly IBacktestingPreparedStore? store=stores.SingleOrDefault();
 readonly IBacktestingPreparedResidentRunnerFactory? runnerFactory=runnerFactories?.SingleOrDefault();IBacktestingResidentRunner? preparedRunner;Guid? runnerContext;string? runnerReason;
 BacktestingPreparedResidentContext? current;BacktestingPreparedStoreSelection? selection;string? failure;ImmutableArray<string> runtimeStrategies=[];
 public BacktestingPreparedResidentContext? Current{get{lock(view)return current;}}
 public BacktestingPreparedResidentStatus Status()
 {
  lock(view){var available=current is not null;var status=resident.Status();return new(failure is not null?"LoadFailed":available?status.SessionState:"ConfigurationRequired",failure??status.UnavailableReason,selection?.SelectionVersion,current?.ProfileId,current?.Revision,current?.SessionDate,runtimeStrategies,available,resident.HasRunner,selection?.Configuration.SelectedStrategies??[]);}
 }
 public BacktestingPreparedResidentStatus SelectResidentStrategies(ImmutableArray<string> strategies)
 {
  using var change=resident.AcquireConfigurationChange();lock(view)
  {
   if(current is null||selection is null)throw new BacktestingControlFailure(503,"BACKTEST.RESIDENT.CONFIGURATION_REQUIRED");
   BacktestingPreparedConfigurationValidation.Selection(selection.Configuration,current.SessionDate,strategies);
   Stage(current,selection with{Configuration=selection.Configuration with{SelectedStrategies=strategies}});return Status();
  }
 }
 public void ReportLoadFailure(string code){using var change=resident.AcquireConfigurationChange();InvalidateCore(code);}
 public async Task<BacktestingPreparedResidentContext?> LoadSelectedAsync(CancellationToken token=default)
 {
  await gate.WaitAsync(token).ConfigureAwait(false);try
  {
   if(Current is{} loaded)return loaded;
   using var change=resident.AcquireConfigurationChange();
   if(store is null){InvalidateCore(null);return null;}InvalidateCore(null);
   try{var selected=await store.LoadSelectedAsync(token).ConfigureAwait(false);return selected is null?null:await LoadCoreAsync(selected,token).ConfigureAwait(false);}
   catch(OperationCanceledException)when(token.IsCancellationRequested){InvalidateCore("BACKTEST.PREPARED.LOAD_CANCELLED");throw;}
   catch(Exception error){InvalidateCore(Code(error));return null;}
  }finally{gate.Release();}
 }
 public async Task<BacktestingPreparedStoreSelection> SelectAsync(long expected,Guid profile,long revision,DateOnly date,ImmutableArray<string> strategies,CancellationToken token=default)
 {
  await gate.WaitAsync(token).ConfigureAwait(false);try
  {
   using var change=resident.AcquireConfigurationChange();if(store is null)throw new BacktestingControlFailure(503,"BACKTEST.PREPARED.STORE_NOT_CONFIGURED");
   BacktestingPreparedStoreSelection? prior;lock(view)prior=selection;
   if(prior is not null&&prior.SelectionVersion==expected&&prior.Configuration.Definition.ProfileId==profile&&prior.Configuration.Definition.Revision==revision&&prior.Configuration.SelectedSessionDate==date&&prior.Configuration.SelectedStrategies.SequenceEqual(strategies)&&Current is{} cached){Stage(cached,prior);return prior;}
   try{var selected=await store.SelectAsync(expected,profile,revision,date,strategies,token).ConfigureAwait(false);await LoadCoreAsync(selected,token).ConfigureAwait(false);return selected;}
   catch(Exception error){InvalidateCore(Code(error));throw;}
  }finally{gate.Release();}
 }
 // Caller already owns the resident maintenance lease throughout atomic Apply/Save.
 internal void SavedSelectionChanged(BacktestingPreparedStoreSelection selected)
 {
  lock(view){if(current is{} c&&Matches(c,selected)){selection=selected;Stage(c,selected);return;}current=null;selection=null;runtimeStrategies=[];failure=null;resident.ClearPreparedData();}
 }
 internal void SavedSelectionOutcomeUnknown()=>InvalidateCore("BACKTEST.SETUP.SAVE_OUTCOME_UNKNOWN_CHECK_SAVED_SELECTION");
 async Task<BacktestingPreparedResidentContext> LoadCoreAsync(BacktestingPreparedStoreSelection selected,CancellationToken token)
 {
  BacktestingPreparedResidentContext? prior;lock(view)prior=current;
  if(prior is not null&&Matches(prior,selected)){lock(view){selection=selected;failure=null;}Stage(prior,selected);return prior;}
  InvalidateCore(null);var loadTimestamp=Stopwatch.GetTimestamp();var config=selected.Configuration;
  var reference=config.Sessions.SingleOrDefault(x=>x.SessionDate==config.SelectedSessionDate)??throw new BacktestingControlFailure(503,"BACKTEST.PREPARED.SAVED_SESSION_MISSING");
  var payload=await store!.LoadSessionAsync(config.Definition.ProfileId,config.Definition.Revision,config.SelectedSessionDate,token).ConfigureAwait(false);
  // Saved-selection reread fences an external metadata writer; it is a load, not preparation/requalification.
  var confirmed=await store.LoadSelectedAsync(token).ConfigureAwait(false);
  if(confirmed is null||confirmed.SelectionVersion!=selected.SelectionVersion)throw new BacktestingControlFailure(409,"BACKTEST.PREPARED.STALE_LOAD");
  if(payload.Version!=config.Definition.PayloadContractVersion||payload.SessionDate!=config.SelectedSessionDate||payload.LoadedByteLength is<1||payload.LoadedByteLength>config.Definition.Limits.MaximumPreparedBytes)throw new BacktestingControlFailure(503,"BACKTEST.PREPARED.SAVED_PAYLOAD_MISMATCH");
  var loaded=new BacktestingPreparedResidentContext(Guid.NewGuid(),config.Definition.ProfileId,config.Definition.Revision,config.SelectedSessionDate,reference.PayloadSha256,payload,payload.LoadedByteLength,config.Definition);
  Stage(loaded,selected);lock(view){current=loaded;selection=selected;failure=null;}resident.RecordDataLoad(Stopwatch.GetElapsedTime(loadTimestamp).TotalMilliseconds,true);return loaded;
 }
 static bool Matches(BacktestingPreparedResidentContext c,BacktestingPreparedStoreSelection s)=>c.ProfileId==s.Configuration.Definition.ProfileId&&c.Revision==s.Configuration.Definition.Revision&&c.SessionDate==s.Configuration.SelectedSessionDate&&s.Configuration.Sessions.Any(x=>x.SessionDate==c.SessionDate&&x.PayloadSha256==c.PayloadSha256);
 void Stage(BacktestingPreparedResidentContext c,BacktestingPreparedStoreSelection s)
 {
  if(runnerFactory is not null&&runnerContext!=c.PreparedSessionId)
  {
   runnerContext=c.PreparedSessionId;runnerReason=null;
   try{preparedRunner=runnerFactory.Create(c)??throw new InvalidOperationException("Prepared runner factory returned no runner.");}
   catch(BacktestingControlFailure error)when(error.Message=="BACKTEST.PREPARED.EXPLICIT_PREPARATION_REQUIRED"){preparedRunner=null;runnerReason=error.Message;}
  }
  resident.StagePreparedData(new(c.PreparedSessionId,c.Revision,new(s.Configuration.Definition.Name,c.PayloadSha256,c.PayloadSha256,c.SessionDate,c.SessionDate),s.Configuration.SelectedStrategies,c.InputBytes,c.Definition?.Limits.MaximumResultBytes??16777216){PreparedProfileId=s.Configuration.Definition.ProfileId},preparedRunner,runnerReason,runnerFactory is not null);lock(view)runtimeStrategies=s.Configuration.SelectedStrategies;
 }
 void InvalidateCore(string? reason){preparedRunner=null;runnerContext=null;runnerReason=null;lock(view){current=null;selection=null;runtimeStrategies=[];failure=reason;}resident.ClearPreparedData();}
 static string Code(Exception error)=>error is BacktestingControlFailure?error.Message:error is OperationCanceledException?"BACKTEST.PREPARED.LOAD_CANCELLED":"BACKTEST.PREPARED.SAVED_DATA_LOAD_FAILED";
}
