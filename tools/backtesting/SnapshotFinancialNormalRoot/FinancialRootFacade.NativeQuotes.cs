using System.Buffers.Binary;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialNativeJournal;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialActualQuoteReceipt(Guid ActualFrameId,long ActualFrameSequence,long OriginalQuoteSequence,bool LiquidityWithdrawn,int ActualMatchedOrders,bool FinancialCompletionInferred=false);
internal sealed record FinancialActualQuoteInput(EmulatorQuote Quote,long OriginalSequence,bool Withdraw);
internal static class FinancialNativeQuoteInput
{
 internal static FinancialActualQuoteInput? Read(LivePublication actual,NativeJournalBinding b,DateTimeOffset actualNow,Guid frameId,long frameSequence,string isolationScope)
 {
  Span<byte> generation=stackalloc byte[16];b.WorkerGeneration.TryWriteBytes(generation);
  if(frameId==Guid.Empty||frameSequence<=0||string.IsNullOrWhiteSpace(isolationScope)||actual.Size!=656||actual.Reserved!=0||actual.Source.Size!=128||actual.Source.GenerationLow!=BinaryPrimitives.ReadUInt64LittleEndian(generation)||actual.Source.GenerationHigh!=BinaryPrimitives.ReadUInt64LittleEndian(generation[8..])||actual.Source.Kind is not(1 or 2)||actual.Source.Lane!=MarketDataLane.FuturesGlbx||actual.Source.Instrument!=b.Instrument||actual.ObservedAtUtc!=actualNow)throw new InvalidDataException("FINANCIAL.QUOTE.ORIGINAL_NATIVE_PUBLICATION_REQUIRED");
  if(actual.Source.Kind!=1)return null;
  if(!actual.TryGetMarketPrice(b.Session.Contract,AssetTypeId.Futures,out var market)||market.PublisherId!=b.Publisher||market.ValueDate!=b.Session.Date||!actual.TryGetLastQuote(b.Session.Contract,b.Session.Date,out var quote))throw new InvalidDataException("FINANCIAL.QUOTE.ACTUAL_NATIVE_BOOK_REQUIRED");
  var provenance=string.Create(CultureInfo.InvariantCulture,$"{isolationScope}/Databento/GLBX.MDP3/{b.Publisher}/{b.Instrument}/replay/{frameId:N}/{quote.SourceSequence}");
  var valid=quote.BidPrice is{ } bid&&quote.AskPrice is{ } ask&&bid>0&&ask>=bid&&quote.BidSize>0&&quote.AskSize>0;
  return new(new(b.Session.Contract,quote.BidPrice??0,quote.AskPrice??0,checked((int)quote.BidSize),checked((int)quote.AskSize),quote.EventTimestamp.UtcDateTime,b.ControlGeneration,frameSequence,provenance),quote.SourceSequence,!valid);
 }
}
public sealed partial class FinancialRootFacade
{
 /// <summary>One genuine native book to the existing run ledger. The normal domain quote
 /// notification is deliberately not also delivered: NativeReplay owns this input.</summary>
 public async ValueTask<FinancialActualQuoteReceipt?> ApplyActualNativeQuoteAsync(LivePublication actual,FinancialNativeSourceOwners source,FinancialCausalBarrier.Work actualFrame,CancellationToken token)
 {
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);source.RequireActualClock(clock);
  var b=source.SourceBinding;var registry=provider.GetRequiredService<FinancialCausalWorkRegistry>();
  if(!ReferenceEquals(source,actualNativeSourceOwners)||registry.RequireCurrentRootFrame(clock,owner)!=actualFrame.FrameId||actualFrame.FrameSequence<=0||actualProtectionSourceBinding!=b)throw new InvalidDataException("FINANCIAL.QUOTE.ACTUAL_SOURCE_AND_FRAME_REQUIRED");
  var input=FinancialNativeQuoteInput.Read(actual,b,clock.GetUtcNow(),actualFrame.FrameId,actualFrame.FrameSequence,emulatorClock.IsolationScope);if(input is null)return null;
  var broker=injector.GetInstance<ITradeBroker>();var ledger=injector.GetInstance<EmulatorLedger>();
  if(broker.Environment!=BrokerEnvironment.Emulator||broker.AccountAlias!=invocation.Subject.AccountId||broker.QuoteIngressOwner!=BrokerQuoteIngressOwner.NativeReplay||ledger.AccountAlias!=broker.AccountAlias||ledger.Generation!=broker.Generation)throw new InvalidDataException("FINANCIAL.QUOTE.EXACT_EMULATOR_OWNER_REQUIRED");
  ledger.VerifyBacktestingClock(emulatorClock);token.ThrowIfCancellationRequested();owner.Check();
  var q=input.Quote;var matches=input.Withdraw?0:ledger.PublishBacktestingQuote(emulatorClock,q);
  if(input.Withdraw)ledger.WithdrawBacktestingQuote(emulatorClock,q.ContractId,q.MarketTimeUtc,q.SourceEpoch,q.SourceSequence,q.MarketDataSource!);
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);return new(actualFrame.FrameId,actualFrame.FrameSequence,input.OriginalSequence,input.Withdraw,matches);
 }
}
