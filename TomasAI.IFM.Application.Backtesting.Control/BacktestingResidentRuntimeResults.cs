using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Local references; encoding and content hashes are export concerns.</summary>
public sealed record BacktestingResidentRuntimeBatch(long Sequence,EsDailyRuntimeGroupResult Result)
{[System.Text.Json.Serialization.JsonIgnore]public IEsDailyRuntimePayloadMaterializer? PayloadMaterializer{get;init;}}
public readonly record struct BacktestingResidentSourceTrade(long OriginalOrdinal,long EventNs,long AvailableNs,decimal Price);
public interface IBacktestingResidentSourceTrades
{int RowCount{get;}int ConsumedRows{get;}BacktestingResidentSourceTrade? TradeAt(int index);}
public sealed record BacktestingResidentSourceProgress(Guid RunId,Guid SourceEpoch,IBacktestingResidentSourceTrades Source,int ConsumedRows){public int ConsumedSignals{get;init;}}
public sealed record BacktestingResidentRuntimeView(Guid RunId,long Generation,long Revision,Guid SourceEpoch,long ReservedBytes,ImmutableArray<BacktestingResidentRuntimeBatch> Batches,bool IsPartial)
{[System.Text.Json.Serialization.JsonIgnore]public BacktestingResidentSourceProgress? SourceProgress{get;init;}}
public interface IBacktestingRuntimeResultSink:IBacktestingResidentResultSink
{void PublishRuntime(BacktestingResidentRuntimeBatch batch);
 void BindSourceTrades(Guid runId,Guid sourceEpoch,IBacktestingResidentSourceTrades source){} }
