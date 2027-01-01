using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamFinancialSourceOwner
{
 public async ValueTask BeforeSourceAsync(BacktestingPreparedReplayRecord row,CancellationToken token)
 {
  Enter(token);
  try{
   if(drained||completing||fault is not null||current is not null||row.Ordinal<=lastRow||rows>=settings.MaximumSourceFrames||
      row.InstrumentId!=resources.Instrument.Instrument||row.PublisherId!=resources.Instrument.Publisher)
    throw new InvalidDataException("BACKTEST.RAM_SOURCE.ORDERED_PREPARED_ROW_REQUIRED");
   resources.Source.RequireHealthy();var target=ReplayInputMerge.ClockInstant(row.AvailableNs);
   while(resources.Clock.NextTimerUtc is{} due&&due<target)
   {
    CoalesceIdleTimers(target);
    due=resources.Clock.NextTimerUtc??target;if(due>=target)break;
    if(CoalesceDueIdleHousekeeping(due))continue;
    resources.Clock.AdvanceClockTo(due);await DispatchTimersAsync(token).ConfigureAwait(false);
   }
   resources.Clock.AdvanceClockTo(target);current=row;CurrentRamOrigin=null;
   if(row.Kind==BacktestingPreparedReplayKind.Book||row.QuoteChannelBound)PublishBook(row);
  }catch(Exception error){Failed(error);throw;}finally{Volatile.Write(ref operation,0);}
 }
 void CoalesceIdleTimers(DateTimeOffset target)
 {
  // Ordinary nearby rows keep the original dispatch path without scanning causal receipts.
  if(target-resources.Clock.GetUtcNow()<=TimeSpan.FromSeconds(3))return;
  using var runScope=enterResidentRun?.Invoke();
  if(resources.IdleCoalescingBoundaryUtc is not{} sessionBoundary||resources.Paper.ActiveGrant is not{} grant||grant.ValidUntilUtc.Kind!=DateTimeKind.Utc)return;
  var input=resources.Paper.ReadWaveFinancialInput();var usage=resources.Work.CaptureUsage();
  if(input.Account!=grant.AccountAlias||input.Contract!=resources.Instrument.ContractId||input.PortfolioId!=grant.PortfolioId||input.FundId!=grant.FundId||
   !CanCoalesceIdle(input,resources.Source.OpeningCount,usage.PendingReceipts,usage.CurrentPendingCausalWork,
    resources.Paper.Ready&&resources.Paper.OpeningBlockReason is null,resources.Scheduler.HasDueWork))return;
  var expiry=new DateTimeOffset(DateTime.SpecifyKind(grant.ValidUntilUtc,DateTimeKind.Utc));
  var boundary=target<sessionBoundary?target:sessionBoundary;if(expiry<boundary)boundary=expiry;
  if(boundary>resources.Clock.GetUtcNow())
  {
   var skipped=resources.Scheduler.CoalesceIdleFinancialTimersBefore(boundary);
   if(skipped>0){Interlocked.Add(ref idleCoalescedCallbacks,skipped);Interlocked.Increment(ref idleCoalescingPasses);}
  }
 }
 bool CoalesceDueIdleHousekeeping(DateTimeOffset due)
 {
  using var runScope=enterResidentRun?.Invoke();
  if(resources.IdleCoalescingBoundaryUtc is not{} boundary||due>=boundary||resources.Paper.ActiveGrant is not{} grant||
   grant.ValidUntilUtc.Kind!=DateTimeKind.Utc||due>=new DateTimeOffset(grant.ValidUntilUtc))return false;
  var input=resources.Paper.ReadWaveFinancialInput();var usage=resources.Work.CaptureUsage();
  if(input.Account!=grant.AccountAlias||input.Contract!=resources.Instrument.ContractId||input.PortfolioId!=grant.PortfolioId||input.FundId!=grant.FundId||
   !CanCoalesceIdle(input,resources.Source.OpeningCount,usage.PendingReceipts,usage.CurrentPendingCausalWork,
    resources.Paper.Ready&&resources.Paper.OpeningBlockReason is null,resources.Scheduler.HasDueWork))return false;
  var skipped=resources.Scheduler.CoalesceIdleFinancialHousekeepingAt(due);
  if(skipped==0)return false;
  Interlocked.Add(ref idleCoalescedCallbacks,skipped);Interlocked.Increment(ref idleCoalescingPasses);return true;
 }
 internal static bool CanCoalesceIdle(EsDailyWaveFinancialInput input,int ramOpenings,int pendingReceipts,long causalWork,bool ownerReady,bool dueWork)
  =>ownerReady&&!dueWork&&ramOpenings==0&&pendingReceipts==0&&causalWork==1&&input.AdmissionRevision>0&&
   input.AdmissionState==EsDailyStrategyAdmissionState.Normal&&input.PositionState==EsDailyWavePositionState.Flat&&input.SignedQuantity==0&&
   input.HandoffGroupId is null&&input.OpeningOperationId is null&&input.ClosingOperationId is null&&input.AdjustmentOperationId is null&&input.Reason is null;
 void PublishBook(BacktestingPreparedReplayRecord row)
 {
  using(EnterCurrentFrame()){
   executions.RecordQuote(row.Ordinal,resources.Clock.Identity.Generation);
   var time=DateTime.UnixEpoch.AddTicks((row.QuoteObservation?.EventNs??row.EventNs)/100);
   if(row.QuoteChannelBound){
    var q=PreparedQuoteForEmulator(row);
    if(q is not null)
     resources.Ledger.PublishBacktestingQuote(resources.EmulatorClock,new(resources.Instrument.ContractId,q.Bid.Value,q.Ask.Value,checked((int)q.BidQuantity),checked((int)q.AskQuantity),time,resources.Clock.Identity.Generation,row.Ordinal,quoteSource));
    else resources.Ledger.WithdrawBacktestingQuote(resources.EmulatorClock,resources.Instrument.ContractId,time,resources.Clock.Identity.Generation,row.Ordinal,quoteSource);
    return;
   }
   if(!row.Bids.IsDefaultOrEmpty&&!row.Asks.IsDefaultOrEmpty&&Price(row.Bids[0].Price) is var bid&&Price(row.Asks[0].Price) is var ask&&
      bid>0&&ask>=bid&&row.Bids[0].Quantity>0&&row.Asks[0].Quantity>0)
    resources.Ledger.PublishBacktestingQuote(resources.EmulatorClock,new(resources.Instrument.ContractId,bid,ask,
     checked((int)row.Bids[0].Quantity),checked((int)row.Asks[0].Quantity),time,resources.Clock.Identity.Generation,row.Ordinal,quoteSource));
   else resources.Ledger.WithdrawBacktestingQuote(resources.EmulatorClock,resources.Instrument.ContractId,time,resources.Clock.Identity.Generation,row.Ordinal,quoteSource);
  }
 }
 internal static BacktestingPreparedQuotePublication? PreparedQuoteForEmulator(BacktestingPreparedReplayRecord row)
 {
  var q=row.QuoteObservation;
  return row.QuoteChannelBound&&q is{Bid:>0,Ask:>0,BidQuantity:>0 and <=int.MaxValue,AskQuantity:>0 and <=int.MaxValue}&&q.Ask>=q.Bid&&q.Bid%.25m==0&&q.Ask%.25m==0&&q.AvailableNs<=row.AvailableNs&&q.AvailableNs>=Math.Max(q.EventNs,q.ReceiveNs)&&q.EventNs>0&&q.InstrumentId==row.InstrumentId?q:null;
 }
 public async ValueTask CommitSourceAsync(HistoricalNativeSourceUpdate update,CancellationToken token)
 {
  Enter(token);
  try{
   if(current is not{Kind:BacktestingPreparedReplayKind.Trade} row||completing||fault is not null||update.Facts.SourceEpoch!=SourceEpoch||
      update.Facts.Frame.EventNs!=row.EventNs||update.Facts.Frame.Price!=Price(row.TradePrice!)||update.Facts.Frame.Size!=row.TradeQuantity)
    throw new InvalidDataException("BACKTEST.RAM_SOURCE.CALCULATION_CONTEXT_MISMATCH");
   // Restored calculation/Wave ordinals include the native seed; owner delivery starts at one.
   var source=update.Facts.Frame;var deliverySequence=checked(resources.Source.LastSequence+1);
   var bull=update.BullSignal;var bear=update.BearSignal;EsDailyTrendExtremeField? extreme=null;
   if(bull is not null&&(int)bull.IntrinsicTimeMode is 1 or 2 or 7&&double.IsFinite(bull.TrendExtreme)&&bull.TrendExtreme>0)
    extreme=new((decimal)bull.TrendExtreme,SourceEpoch,source.Ordinal,Guid.NewGuid(),source.EventNs,row.AvailableNs,(int)bull.IntrinsicTimeMode,
     bull.IntrinsicTimeTrend==IntrinsicTimeTrendType.UpTrend?1:-1){AvailabilityBasis=EsDailyExitPolicyVersions.PreparedSourceAvailability};
   var monitoring=new EsDailyMonitoringFrame(SourceEpoch,resources.Instrument.ContractId,resources.Source.Identity.Session.Date,
    deliverySequence,source.EventNs,source.Price,source.Size,bull?.IntrinsicTimeMode==IntrinsicTimeModeType.TrendOvershootExtended,
    bull?.IntrinsicTimeTrend==IntrinsicTimeTrendType.UpTrend?1:-1,bear?.IntrinsicTimeMode==IntrinsicTimeModeType.TrendOvershootExtended,
    bear?.IntrinsicTimeTrend==IntrinsicTimeTrendType.UpTrend?1:-1,!update.OriginalPrefixComplete)
    {TrendExtremeField=extreme,ObservationAvailableNs=row.AvailableNs,TrendExtremeCoverage=EsDailyExitPolicyVersions.CompletePreparedTrendExtremeCoverage};
   var observation=new EsDailyRamObservation(resources.Source.Identity,deliverySequence,monitoring,row.AvailableNs)
    {CalculationSourceOrdinal=source.OriginalSourceOrdinal??source.Ordinal};
   using(EnterCurrentFrame())await resources.Paper.ObserveOrderedRamFrameAsync(observation,token).ConfigureAwait(false);
   executions.SourceAdvanced();CurrentRamOrigin=new(RunId,SourceEpoch,observation,observation.CalculationSourceOrdinal);
  }catch(Exception error){Failed(error);throw;}finally{Volatile.Write(ref operation,0);}
 }
 public async ValueTask AfterSourceAsync(BacktestingPreparedReplayRecord row,CancellationToken token)
 {
  Enter(token);
  try{
   if(current!=row||completing||fault is not null)throw new InvalidOperationException("BACKTEST.RAM_SOURCE.CURRENT_ROW_REQUIRED");
   using(EnterCurrentFrame())resources.Paper.ObserveRamClock(token);
   if(resources.Clock.NextTimerUtc<=resources.Clock.GetUtcNow())await DispatchTimersAsync(token).ConfigureAwait(false);
   using(EnterCurrentFrame())await resources.AwaitCurrentMaterialBoundaryAsync!(token).ConfigureAwait(false);
   // An explicitly authorized private qualification may freeze an actual durable close here.
   // The ordinary route has no callback, I/O, polling or per-row journal at this boundary.
   if(qualificationBoundary is{} boundary)using(EnterCurrentFrame())await boundary(row.Ordinal,token).ConfigureAwait(false);
   rows++;lastRow=row.Ordinal;current=null;
  }catch(Exception error){Failed(error);throw;}finally{Volatile.Write(ref operation,0);}
 }
 async ValueTask DispatchTimersAsync(CancellationToken token)
 {
  using(EnterCurrentFrame()){
   if(++timerCallbacks>settings.MaximumTimerCallbacks)throw new InvalidOperationException("BACKTEST.RAM_SOURCE.TIMER_LIMIT");
   resources.Clock.DispatchDueTimers(settings.MaximumTimerCallbacks);
   resources.Paper.ObserveRamClock(token);
   if(resources.Scheduler.HasDueWork)await resources.Scheduler.DispatchFiniteDueAsync(frame!,FiniteSchedulerOwners,token).ConfigureAwait(false);
   await resources.AwaitCurrentMaterialBoundaryAsync!(token).ConfigureAwait(false);
  }
 }
}
