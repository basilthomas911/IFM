using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
namespace IFM.Qualification.EsDailyLiveSource;
/// <summary>Actual native owner remains authoritative; only the normal resident historical market projection is composed here.</summary>
public sealed class CaseFeedSourceView(EsDailyTypedLiveSourceReader native,BacktestingPreparedMarketProjection market):IEsDailySnapshotSourceViewReader
{
 public BacktestingPreparedReplayRecord? Current { get; set; }
 public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger)=>native.Read(trigger);
 public ImmutableArray<EsDailySnapshotAuxiliaryPublication> ReadAuxiliary(EsDailySnapshotCaptureTrigger trigger)
  =>native.ReadAuxiliary(trigger).Add(market.Read(trigger,Current??throw new InvalidOperationException("No actual source row selected.")));
}
