using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingResidentFinancialSourceOwner
{
 public async ValueTask BeforeSourceAsync(BacktestingPreparedReplayRecord row,CancellationToken token)
 {
  EnterOperation(token);
  try{
   if(!primingPrefix&&primedReplayIndex<primedRows.Length){
    if(currentFrame is not null||currentRow is not null||row!=primedRows[primedReplayIndex]||!resources.Native.Acknowledged.Any(a=>a.OriginalRawOrdinal==(ulong)row.OriginalSequence&&a.EventNs==row.EventNs&&a.ReceiveNs==row.ReceiveNs&&a.AvailableNs==row.AvailableNs))throw new InvalidDataException("BACKTEST.SOURCE.PRIMED_ORIGINAL_PREFIX_CHANGED");
    currentRow=row;replayingPrefix=true;CurrentOrigin=null;CurrentNativePublication=null;return;
   }
   if(drained||completing||fault is not null||currentFrame is not null||currentRow is not null||nextFrame>=frames.Length)throw new InvalidOperationException("BACKTEST.SOURCE.FRESH_NEXT_FRAME_REQUIRED");
   var input=frames[nextFrame];var raw=input.Payload;
   if(row.Ordinal<=lastPreparedOrdinal||row.OriginalSequence!=input.SourceOrdinal||row.EventNs!=raw.EventNs||row.ReceiveNs!=raw.ReceiveNs||row.AvailableNs!=raw.AvailableNs||row.InstrumentId!=raw.Instrument||row.PublisherId!=raw.Publisher||row.Provenance.SourceSha256!=resources.OriginalSourceSha256||row.ProviderSequence is{} provider&&provider!=raw.ProviderSequence)throw new InvalidDataException("BACKTEST.SOURCE.PREPARED_ORIGINAL_FRAME_MISMATCH");
   if(row.Kind==BacktestingPreparedReplayKind.Trade&&(row.TradeQuantity!=raw.TradeSize||row.TradePrice?.ExactText is not{} price||!decimal.TryParse(price,System.Globalization.NumberStyles.Number,System.Globalization.CultureInfo.InvariantCulture,out var parsed)||parsed!=raw.Price/1000000000m))throw new InvalidDataException("BACKTEST.SOURCE.ORIGINAL_TRADE_CHANGED");
   var target=ReplayInputMerge.ClockInstant(row.AvailableNs);
   while(resources.Clock.NextTimerUtc is{} due&&due<target)await DispatchTimerFrameAsync(due,token).ConfigureAwait(false);
   await dispatcher.AcknowledgeNativeClockAsync(resources.Clock.Identity,resources.Clock.GetUtcNow(),token).ConfigureAwait(false);
   resources.Clock.AdvanceClockTo(target);await dispatcher.AcknowledgeNativeClockAsync(resources.Clock.Identity,target,token).ConfigureAwait(false);
   currentFrame=BeginFrame();currentRow=row;CurrentOrigin=null;CurrentNativePublication=null;
   using(EnterCurrentFrame()){
    await dispatcher.DispatchInputAsync(input,currentFrame,token).ConfigureAwait(false);
    await resources.Barrier.WaitForChildrenAsync(currentFrame,token).ConfigureAwait(false);
   }
  }catch(Exception error){Failed(error);throw;}finally{Volatile.Write(ref operation,0);}
 }
 public ValueTask CommitSourceAsync(HistoricalNativeSourceUpdate source,CancellationToken token)
 {
  EnterOperation(token);
  try{
   if(replayingPrefix){
    if(currentRow is not{Kind:BacktestingPreparedReplayKind.Trade} warm||source.Facts.Frame.EventNs!=warm.EventNs)throw new InvalidDataException("BACKTEST.SOURCE.PRIMED_CALCULATION_CONTEXT_CHANGED");
    return ValueTask.CompletedTask;
   }
   if(currentRow is not{Kind:BacktestingPreparedReplayKind.Trade} row||currentFrame is null||completing||fault is not null)throw new InvalidOperationException("BACKTEST.SOURCE.CURRENT_TRADE_FRAME_REQUIRED");
   var applied=resources.Native.CurrentAppliedInput??throw new InvalidOperationException("BACKTEST.SOURCE.ACTUAL_NATIVE_APPLY_REQUIRED");
   if(source.Facts.Frame.EventNs!=row.EventNs||source.Facts.Frame.Price!=applied.Price/1000000000m||source.Facts.Frame.Size!=applied.TradeSize||source.Facts.AvailableNs>KnowledgeCutNs)throw new InvalidDataException("BACKTEST.SOURCE.CALCULATION_CONTEXT_DIFFERS_FROM_ORIGINAL");
   var originals=resources.Native.CurrentCommittedOriginals;
   if(originals.Length!=1)CurrentOrigin=new(EsDailyFieldStatus.NotCaptured,RunId,SourceEpoch,(long)applied.Ordinal,applied.Sequence,applied.AvailableNs,currentFrame.FrameId,resources.Native.Binding.NativeTradeEpoch,null,null,null,null,"Exact original journal association unavailable; calculation context is not an ACK.");
   else{
    var original=originals[0];var committed=original.Committed;
    if(committed.Frame.EventNs!=applied.EventNs||committed.Frame.Price!=applied.Price/1000000000m||original.NativeEpoch!=resources.Native.Binding.NativeTradeEpoch||original.OriginalEventNs!=applied.EventNs)throw new InvalidDataException("BACKTEST.SOURCE.ORIGINAL_JOURNAL_ASSOCIATION_CHANGED");
    CurrentOrigin=new(EsDailyFieldStatus.Present,RunId,SourceEpoch,(long)applied.Ordinal,applied.Sequence,applied.AvailableNs,currentFrame.FrameId,original.NativeEpoch,original.NativeOrdinal,original.CommandId,original.CommandSha256,committed);
    if(resources.Facts.TryRead(original.NativeEpoch,original.NativeOrdinal,out var publication))CurrentNativePublication=publication;
   }
   return ValueTask.CompletedTask;
  }catch(Exception error){Failed(error);throw;}finally{Volatile.Write(ref operation,0);}
 }
 public async ValueTask AfterSourceAsync(BacktestingPreparedReplayRecord row,CancellationToken token)
 {
  EnterOperation(token);
  try{
   if(replayingPrefix){if(currentRow!=row)throw new InvalidDataException("BACKTEST.SOURCE.PRIMED_ROW_CHANGED");primedReplayIndex++;replayingPrefix=false;currentRow=null;return;}
   if(currentRow!=row||currentFrame is null||completing||fault is not null)throw new InvalidOperationException("BACKTEST.SOURCE.EXACT_CURRENT_ROW_REQUIRED");
   using(EnterCurrentFrame()){
    if(row.Kind==BacktestingPreparedReplayKind.Book&&!resources.Native.CurrentCommittedOriginals.IsEmpty)throw new InvalidDataException("BACKTEST.SOURCE.BOOK_ROW_PRODUCED_UNDECLARED_TRADE");
    await resources.Paper.ObserveCommittedReplayFramesAsync(resources.Native.Binding.Session,token).ConfigureAwait(false);
    await resources.Paper.ReconcileReplayFillsAsync(token).ConfigureAwait(false);
    await resources.Barrier.WaitForChildrenAsync(currentFrame,token).ConfigureAwait(false);
    await ObserveCoverageAsync(token).ConfigureAwait(false);
   }
   currentFrame.CompleteAfterDurableEffectsRegistered();await resources.Barrier.WaitForQuiescenceAsync(token).ConfigureAwait(false);
   await dispatcher.AcknowledgeNativeClockAsync(resources.Clock.Identity,resources.Clock.GetUtcNow(),token).ConfigureAwait(false);
   nextFrame++;lastPreparedOrdinal=row.Ordinal;currentRow=null;currentFrame=null;
  }catch(Exception error){Failed(error);throw;}finally{Volatile.Write(ref operation,0);}
 }
 async ValueTask ObserveCoverageAsync(CancellationToken token)
 {
  var owner=await resources.Broker.ReadSubmissionOwnershipAsync(token).ConfigureAwait(false);
  if(primingPrefix&&owner.OwnerEpoch==0&&!owner.ExclusiveOwnerActive&&resources.Paper.ActiveGrant is null){
   var initial=await resources.Broker.GetAccountSnapshotAsync(token).ConfigureAwait(false);
   if(!initial.Complete||initial.Positions.Any(p=>p.SignedQuantity!=0))throw new InvalidDataException("BACKTEST.SOURCE.UNOWNED_PREFIX_NOT_FLAT");
   return;
  }
  var coverage=await resources.Broker.ReadSubmissionCoverageAsync(owner.OwnerEpoch,settings.MaximumBrokerRecords,token).ConfigureAwait(false);
  if(owner.AccountAlias!=resources.Broker.AccountAlias||coverage.AccountAlias!=owner.AccountAlias||coverage.OwnerEpoch!=owner.OwnerEpoch||coverage.CommitRevision<owner.CommitRevision||!coverage.Account.Complete)throw new InvalidDataException("BACKTEST.SOURCE.ACTUAL_BROKER_COVERAGE_REQUIRED");
  observedCoverage=coverage;
 }
}
