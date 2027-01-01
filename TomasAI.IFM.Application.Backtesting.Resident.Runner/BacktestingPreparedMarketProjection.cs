using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Application.Backtesting.Resident.Runner;
/// <summary>Reuses the resident runner's causal market/calendar projection without native, financial or workflow ownership.</summary>
public sealed class BacktestingPreparedMarketProjection
{
 readonly ResidentPreparedSourceView view;
 public BacktestingPreparedMarketProjection(BacktestingPreparedResidentContext prepared,BacktestingPreparedReplayRecord firstRow)
  =>view=new(prepared,null!,BacktestingPreparedConfigurationValidation.Strategies,firstRow);
 public EsDailySnapshotAuxiliaryPublication Read(EsDailySnapshotCaptureTrigger trigger,BacktestingPreparedReplayRecord row)=>view.ReadMarketAuxiliary(trigger,row);
}
