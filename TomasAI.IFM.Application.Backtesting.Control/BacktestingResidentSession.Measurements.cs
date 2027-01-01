using System.Collections.Immutable;
using System.Diagnostics;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentSession
{
 readonly IBacktestingResidentResultStore? resultStore=resultStores?.SingleOrDefault();
 readonly string statusSession=Guid.NewGuid().ToString("N");readonly List<BacktestingResidentStatusRow> statusRows=[];long statusSequence,acceptedTimestamp;
 BacktestingResidentMeasurements measurements=new();string saveState="NotRequested";string? saveError;BacktestingResidentSavedArtifact? savedArtifact;
 Task? saving;BacktestingResidentSaveSnapshot? saveSnapshot;BacktestingResidentSaveInput? saveRequest;
 bool Saving=>saving is{IsCompleted:false};
 bool ResolutionRequired=>resultStore is not null&&current?.IsTerminal==true&&saveState is "NotRequested" or "SaveFailed";
 void AppendStatus(string phase,string message)
 {lock(gate){statusRows.Add(new("resident/"+statusSession+"/"+(++statusSequence).ToString("D12"),clock.GetUtcNow(),phase,message.Length<=512?message:message[..512]));if(statusRows.Count>256)statusRows.RemoveAt(0);}}
 public void RecordColdStartup(double milliseconds)
 {lock(gate){measurements=measurements with{ManagedColdStartupMilliseconds=milliseconds};AppendStatus("Startup","Backtesting API startup completed.");}}
 public void RecordDataLoad(double milliseconds,bool loaded)
 {lock(gate){measurements=measurements with{SelectedDataLoadMilliseconds=milliseconds};AppendStatus("Load",loaded?"Saved session loaded into memory; no preparation performed.":"Saved session load finished without a runnable selection; see readiness details.");}}
 void BeginRunMeasurements(bool financialExecutionEnabled=false)
 {acceptedTimestamp=Stopwatch.GetTimestamp();measurements=measurements with{RunToFirstDecisionMilliseconds=null,ReplayMilliseconds=null,JoinedRunMilliseconds=null,SaveMilliseconds=null};saveState="NotRequested";saveError=null;savedArtifact=null;saveSnapshot=null;saveRequest=null;exporting=null;exportState="NotRequested";exportError=null;exportArtifact=null;exportRequest=null;exportSnapshot=null;discardRequest=null;saving=null;AppendStatus("Run",financialExecutionEnabled?"Fresh in-memory run accepted with an explicitly selected financial owner.":"Fresh in-memory run accepted; financial execution disabled.");}
 void FirstDecisionPublished()
 {if(measurements.RunToFirstDecisionMilliseconds is null){measurements=measurements with{RunToFirstDecisionMilliseconds=Stopwatch.GetElapsedTime(acceptedTimestamp).TotalMilliseconds};AppendStatus("Replay","First completed workflow decisions published.");}}
}
