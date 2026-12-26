using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Local references; encoding and content hashes are export concerns.</summary>
public sealed record BacktestingResidentRuntimeBatch(long Sequence,EsDailyRuntimeGroupResult Result)
{[System.Text.Json.Serialization.JsonIgnore]public IEsDailyRuntimePayloadMaterializer? PayloadMaterializer{get;init;}}
public sealed record BacktestingResidentRuntimeView(Guid RunId,long Generation,long Revision,Guid SourceEpoch,long ReservedBytes,ImmutableArray<BacktestingResidentRuntimeBatch> Batches,bool IsPartial);
public interface IBacktestingRuntimeResultSink:IBacktestingResidentResultSink
{void PublishRuntime(BacktestingResidentRuntimeBatch batch);}
