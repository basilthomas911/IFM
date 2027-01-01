using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed record BacktestingResidentDurableResultReferences(string AuditNamespace,string EvaluationScopeId,string FinancialDatabase,Guid SourceEpoch)
{
 public string AuditEncodingVersion{get;init;}="LegacyJson.v1";
 public string PreparedPayloadSha256{get;init;}="";
 public int ConsumedSourceRows{get;init;}
 public long? LastConsumedAvailableNs{get;init;}
 public long ExpectedRoutingRecords{get;init;}
 public long ExpectedSnapshots{get;init;}
 public long ExpectedDecisions{get;init;}
 public long ExpectedFinalized{get;init;}
 public string? ResourceProfilePath{get;init;}
 public string? ResourceProfileSha256{get;init;}
}
public sealed record BacktestingResidentSavedResult(BacktestingRunReceipt Run,Guid PreparedSessionId,long ConfigurationRevision,ImmutableArray<string> Strategies,string ExecutionOutcome,BacktestingResidentRunResult? Result,BacktestingResidentMeasurements Measurements,BacktestingStartInput Input,ImmutableArray<BacktestingResidentStatusRow> StatusRows,Guid SourceEpoch,Guid? PreparedProfileId,BacktestingResidentDurableResultReferences DurableReferences,BacktestingResidentFinancialStatus? FinancialStatus,BacktestingResidentAuditStatus? AuditStatus,BacktestingResidentFinancialView? FinancialView,string? FinancialViewError)
{
 [System.Text.Json.Serialization.JsonIgnore]public ImmutableArray<BacktestingResidentSourceSignal> SourceSignals{get;init;}
 public const string Version="Backtesting.ResidentSavedResult.MessagePack.v1";
 public string PersistenceOrigin{get;init;}="NativeDatabaseSave";
 public string? OriginalArtifactSha256{get;init;}
 public string? OriginalArtifactReference{get;init;}
 public BacktestingResidentOutput ToOutput(BacktestingResidentSavedArtifact artifact)=>new(Run,PreparedSessionId,ConfigurationRevision,Strategies,ExecutionOutcome,"Saved",Result,null,null,Measurements,StatusRows,null,artifact,Input.StartDate,SourceEpoch){SourceSignals=SourceSignals,FinancialStatus=FinancialStatus,AuditStatus=AuditStatus,FinancialView=FinancialView is null?null:BacktestingResidentFinancialReceiptProjection.Complete(FinancialView),FinancialViewError=FinancialViewError};
}
public interface IBacktestingResidentSavedResultStore
{
 Task<BacktestingResidentSavedResult?> LoadAsync(Guid runId,long generation,CancellationToken token=default);
 Task<IReadOnlyList<BacktestingResidentSavedResult>> ListAsync(int limit=100,CancellationToken token=default);
}
public interface IBacktestingResidentExportStore{Task<BacktestingResidentSavedArtifact> SaveAsync(BacktestingResidentSaveSnapshot snapshot,CancellationToken token);}
