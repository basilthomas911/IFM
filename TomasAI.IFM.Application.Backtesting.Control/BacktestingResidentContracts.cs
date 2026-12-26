using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed record BacktestingResidentPreparedBinding(Guid PreparedSessionId,long ConfigurationRevision,BacktestingInputChoice Choice,ImmutableArray<string> Strategies,long PreparedInputBytes,long MaximumResultBytes=16777216);
public sealed record BacktestingResidentRunContext(Guid RunId,long Generation,Guid PreparedSessionId,long ConfigurationRevision,ImmutableArray<string> Strategies,BacktestingStartInput Input)
{
 public Guid SourceEpoch{get;init;}=Guid.NewGuid();
 public long MaximumResultBytes{get;init;}=16777216;
 // Retained typed-graph reservation, separate from the unchanged encoded export quota.
 public long MaximumRetainedResultBytes{get;init;}=67108864;
 [System.Text.Json.Serialization.JsonIgnore]public IBacktestingResidentResultSink? Results{get;init;}
}
public interface IBacktestingPreparedResidentRunnerFactory
{IBacktestingResidentRunner Create(BacktestingPreparedResidentContext prepared);}
public sealed record BacktestingResidentResultBatch(long Sequence,ImmutableArray<EsDailyStrategySnapshot> Snapshots,ImmutableArray<EsDailyOperatorResult> Decisions);
public interface IBacktestingResidentResultSink{void Publish(BacktestingResidentResultBatch batch);}
public sealed class BacktestingResidentPartialFailure(string code,BacktestingResidentRunResult partial):Exception("BACKTEST.RESIDENT.PARTIAL_FAILURE")
{public string Code{get;}=code;public BacktestingResidentRunResult PartialResult{get;}=partial;}
public sealed record BacktestingResidentResultView(Guid RunId,long Generation,long Revision,Guid SourceEpoch,long Bytes,ImmutableArray<BacktestingResidentResultBatch> Batches,bool IsPartial);
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum BacktestingResidentOutcome { Completed, NoTrade, Error }
public sealed record BacktestingResidentRunResult(BacktestingResidentOutcome Outcome,string Detail,JsonElement Data,bool IsPartial=false);
public interface IBacktestingResidentRunner
{Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext context,CancellationToken cancellationToken);}
public sealed record BacktestingResidentStatus(string Mode,bool BootstrapReady,bool CanStart,bool CanStop,string? UnavailableReason,BacktestingRunReceipt? CurrentRun,BacktestingRunReceipt? ActiveRun,object? Worker,string? WorkerDiscoveryError,Guid? PreparedSessionId,long? ConfigurationRevision,string SessionState,string ExecutionProfile="ResidentInMemory",string SaveState="NotRequested");
public sealed record BacktestingResidentMeasurements(double? ManagedColdStartupMilliseconds=null,double? SelectedDataLoadMilliseconds=null,double? RunToFirstDecisionMilliseconds=null,double? ReplayMilliseconds=null,double? JoinedRunMilliseconds=null,double? SaveMilliseconds=null);
public sealed record BacktestingResidentStatusRow(string Id,DateTimeOffset CreatedAtUtc,string Phase,string Message);
public sealed record BacktestingResidentSavedArtifact(string Revision,long Bytes,string Sha256);
public sealed record BacktestingResidentSaveInput(Guid RunId,long Generation,long ExpectedRevision,Guid OperationId);
public sealed record BacktestingResidentSaveSnapshot(BacktestingRunReceipt Run,Guid PreparedSessionId,long ConfigurationRevision,ImmutableArray<string> Strategies,string ExecutionOutcome,BacktestingResidentRunResult? Result,BacktestingResidentResultView? View,BacktestingResidentMeasurements Measurements,BacktestingStartInput Input,ImmutableArray<BacktestingResidentStatusRow> StatusRows)
{[JsonIgnore]public BacktestingResidentRuntimeView? RuntimeView{get;init;}}
public interface IBacktestingResidentResultStore{Task<BacktestingResidentSavedArtifact> SaveAsync(BacktestingResidentSaveSnapshot snapshot,CancellationToken token);}
public sealed record BacktestingResidentOutput(BacktestingRunReceipt Run,Guid PreparedSessionId,long ConfigurationRevision,ImmutableArray<string> Strategies,string ExecutionOutcome,string SaveState,BacktestingResidentRunResult? Result,string? UnavailableReason,BacktestingResidentResultView? View=null,BacktestingResidentMeasurements? Measurements=null,ImmutableArray<BacktestingResidentStatusRow> StatusRows=default,string? SaveError=null,BacktestingResidentSavedArtifact? SavedArtifact=null,DateOnly? SessionDate=null,Guid? SourceEpoch=null)
{[JsonIgnore]public BacktestingResidentRuntimeView? RuntimeView{get;init;}}

