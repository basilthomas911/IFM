using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace Ifm.SnapshotFinancialRamRecoveryHost;

public sealed record RamRetainedRecoveryResult(string Contract,BacktestingPreparedRamRecoverySetupCut Cut,bool Qualified,
 string PackageIdentity,Guid OriginalRunId,Guid OpeningOperationId,Guid ClosingOperationId,int TradeId,long RecoveredBrokerOwnerEpoch,
 decimal ActualCash,bool NormalGrantRetired,bool ActualFlat,bool NormalServicesJoined,bool StrategyReplay,bool NewSubmission,
 bool QuoteApplied,bool FullCrashRecoveryQualified)
{
 public TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyRamSourceKind SourceKind{get;init;}=TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyRamSourceKind.PreparedHistorical;
 public string Scope{get;init;}="DurableAcceptedPendingCloseOrAlreadyFilledCloseOnly";
}
public sealed record RamPreparedRecoveryQuoteReceipt(WorkerPinnedFile PreparedPayload,long LastProcessedSourceOrdinal,long QuoteOrdinal,
 long OriginalSequence,long EventNs,long AvailableNs,EmulatorQuote Quote,int MatchedOrders)
{
 public BacktestingPreparedSourceClassification Classification{get;init;}
}

/// <summary>Bounded two-cut financial-only qualification. It never creates a capital baseline, an opening,
/// a replacement close or a source producer. Caller establishes the exact frozen current replay frame.</summary>
public static class RamRetainedRecoveryRuntime
{
 // Same prepared-input options as the normal qualification runner; persisted store inputs may
 // use numeric enums and frozen source bundles may use names. Financial packet decoding stays strict.
 static readonly JsonSerializerOptions PreparedJson=new(){PropertyNameCaseInsensitive=true,
  Converters={new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues:true)}};
 public static async Task<RamRetainedRecoveryResult> RunAsync(RamRetainedFinancialRecoveryBinding binding,
  RamRetainedServiceComposition composition,EsDailySingleActorExecutionProfile originalProfile,
  BacktestingPreparedRamRecoverySetupCut cut,Func<CancellationToken,ValueTask<RamPreparedRecoveryQuoteReceipt>>? applyPendingQuote,
  string outputDirectory,CancellationToken token)
 {
  if(!Enum.IsDefined(cut)||!Path.IsPathFullyQualified(outputDirectory)||RamRecoveryFiles.DirectoryExists(outputDirectory))
   throw new InvalidDataException("RECOVERY.RAM.EXACT_FRESH_OUTPUT_AND_CUT_REQUIRED");
  RamRecoveryFiles.CreateDirectory(outputDirectory);
  void Write(string name,object value)=>RamRecoveryFiles.WriteImmutable(Path.Combine(outputDirectory,name),value);
  Write("recovery-start.json",new{Contract="RAM.DurableCloseRecoveryStart.v1",Cut=cut,binding.OriginalRunId,binding.RecoveryOperationId,
   PackageIdentity=BacktestingPreparedFinancialAdmission.PackageIdentity(),FullCrashRecoveryQualified=false,StrategyReplay=false,NewSubmission=false});
  var owner=await RamRetainedFinancialExecutionOwner.StartAsync(binding,composition.Services,originalProfile,token).ConfigureAwait(false);
  composition.RetainedOwner=owner;
  var before=await owner.InspectExistingCloseAsync(token).ConfigureAwait(false);var existing=before.Orders.Single(o=>o.Request.IsClosing);
  var expectedFilled=cut==BacktestingPreparedRamRecoverySetupCut.CloseFilledAcknowledgementLost;
  if(existing.Filled!=expectedFilled||existing.Cancelled||existing.FilledUnits!=(expectedFilled?1:0)||
   before.Orders.Length!=2||existing.Identity?.TradeId!=binding.TradeId)
   throw new InvalidDataException("RECOVERY.RAM.ACTUAL_DECLARED_CLOSE_CUT_REQUIRED");
  Write("adopted-existing-close.json",new{Actual=before,ExistingClose=existing,owner.RecoveredBrokerOwnerEpoch,NewSubmission=false});
  var observationIds=before.Observations.Select(o=>o.ObservationId).Order().ToArray();
  var quoteApplied=false;
  if(expectedFilled){if(applyPendingQuote is not null)throw new InvalidDataException("RECOVERY.RAM.FILLED_CASE_CANNOT_APPLY_QUOTE");}
  else{
   if(applyPendingQuote is null)throw new InvalidDataException("RECOVERY.RAM.PENDING_REQUIRES_GENUINE_PREPARED_QUOTE");
   var quote=await applyPendingQuote(token).ConfigureAwait(false);quoteApplied=true;Write("genuine-prepared-quote.json",quote);
  }
  var after=await owner.ReadAndReconcileAsync(token).ConfigureAwait(false);
  RequireClosed(after,binding);
  if(after.Orders.Single(o=>o.Request.IsClosing).Request.OperationId!=existing.Request.OperationId||
   expectedFilled&&!after.Observations.Select(o=>o.ObservationId).Order().SequenceEqual(observationIds))
   throw new InvalidDataException("RECOVERY.RAM.NO_DUPLICATE_OR_REPLACEMENT_CLOSE_REQUIRED");
  Write("actual-closed-coverage.json",after);
  var repeatScope=new FinancialReadScope{PortfolioId=binding.PortfolioId,Access=new("RamRetainedCloseRecovery",["LedgerRead"],[binding.PortfolioId])};
  var repeatQueries=new FinancialQueryStore(composition.Services.Transactions,timeProvider:composition.Services.BusinessClock);
  var beforeTrial=await repeatQueries.ReadAsync(repeatScope,new GetTrialBalanceRequest(),token).ConfigureAwait(false);
  var beforeRepeat=await composition.Services.Financial.ReadAsync(binding.PortfolioId,token).ConfigureAwait(false);
  var repeated=await owner.ReadAndReconcileAsync(token).ConfigureAwait(false);RequireClosed(repeated,binding);
  var afterRepeat=await composition.Services.Financial.ReadAsync(binding.PortfolioId,token).ConfigureAwait(false);
  var afterTrial=await repeatQueries.ReadAsync(repeatScope,new GetTrialBalanceRequest(),token).ConfigureAwait(false);
  if(beforeTrial.Value is null||afterTrial.Value is null||FinancialCanonicalHash.Compute(beforeTrial.Value)!=FinancialCanonicalHash.Compute(afterTrial.Value)||
   !beforeRepeat.AvailableCash.OrderBy(p=>p.Key).SequenceEqual(afterRepeat.AvailableCash.OrderBy(p=>p.Key))||!after.Observations.Select(o=>o.ObservationId).Order().SequenceEqual(repeated.Observations.Select(o=>o.ObservationId).Order())||
   FinancialCanonicalHash.Compute(beforeRepeat.Book)!=FinancialCanonicalHash.Compute(afterRepeat.Book))
   throw new InvalidDataException("RECOVERY.RAM.REPEATED_RECONCILIATION_CHANGED_FINANCIAL_VALUE");
  Write("repeated-reconciliation.json",new{Before=beforeRepeat,After=afterRepeat,SameObservationIdentities=true});
  var intent=await owner.PrepareRetirementIntentAsync(Path.Combine(outputDirectory,"retirement-intent.json"),token).ConfigureAwait(false);
  var retired=await owner.RetireAsync(intent,token).ConfigureAwait(false);Write("normal-retirement.json",new{Intent=intent,ActualReceipt=retired});
  var released=await RamReleasedBrokerRead.ReadReleasedAsync(composition.Broker,composition.Ledger,composition.Store,binding.Account,token).ConfigureAwait(false);
  var scope=new FinancialReadScope{PortfolioId=binding.PortfolioId,Access=new("RamRetainedCloseRecovery",["LedgerRead"],[binding.PortfolioId])};
  var queries=new FinancialQueryStore(composition.Services.Transactions,timeProvider:composition.Services.BusinessClock);
  var date=DateOnly.FromDateTime(binding.RecoveryBusinessUtc);
  var financial=await queries.ReadObserverSnapshotAsync(scope with{FundId=binding.FundId},new(date,date),token).ConfigureAwait(false);
  var trial=await queries.ReadAsync(scope,new GetTrialBalanceRequest(),token).ConfigureAwait(false);
  var capacity=await queries.ReadAsync(scope,new GetCapacityUsageRequest(),token).ConfigureAwait(false);
  var active=await new EsDailyStandingGrantStore(composition.Services.Transactions).FindActiveAsync(binding.PortfolioId,binding.GrantId,token).ConfigureAwait(false);
  if(financial.Value is null||trial.Value is null||capacity.Value is null||active is not null||!trial.Value.Balanced||
   financial.Value.Balances.BookId!=binding.BookId||financial.Value.Balances.PendingWithdrawals!=0||
   financial.Value.Balances.AvailableCash!=released.Account.CashBalance||capacity.Value.Scopes.Any(s=>s.Held!=0||s.Working!=0||s.Position!=0)||
   released.Account.Positions.Any(p=>p.SignedQuantity!=0))throw new InvalidOperationException("RECOVERY.RAM.ACTUAL_DURABLE_FLAT_READBACK_REQUIRED");
  Write("financial-readback.json",new{ReleasedBroker=released,Financial=financial,Trial=trial,CompleteCapacity=capacity,ActualActiveGrant=active});
  await owner.DisposeAsync();await composition.DisposeAsync();composition.RetainedOwner=null;
  var result=new RamRetainedRecoveryResult("RAM.DurableCloseRecoveryResult.v1",cut,true,BacktestingPreparedFinancialAdmission.PackageIdentity(),
   binding.OriginalRunId,binding.OpeningOperationId,existing.Request.OperationId,binding.TradeId,owner.RecoveredBrokerOwnerEpoch,released.Account.CashBalance,
   true,true,true,false,false,quoteApplied,false);
  Write("recovery-result.json",result);return result;
 }
 static void RequireClosed(BrokerSubmissionRecovery coverage,RamRetainedFinancialRecoveryBinding binding)
 {
  if(!coverage.Account.Complete||coverage.Account.Positions.Any(p=>p.SignedQuantity!=0)||coverage.Orders.Length!=2||
   coverage.Orders.Any(o=>!o.Filled||o.Cancelled)||coverage.Orders.Count(o=>o.Request.IsClosing)!=1||
   coverage.Receipts.Any(r=>r.Outcome==BrokerDispatchOutcome.OutcomeUnknown)||
   coverage.Orders.Any(o=>o.Identity?.TradeId!=binding.TradeId||o.Identity.GrantId!=binding.GrantId))
   throw new InvalidOperationException("RECOVERY.RAM.ACTUAL_ORIGINAL_CLOSED_COVERAGE_REQUIRED");
 }

 /// <summary>Cold bounded source selection. Chooses the earliest actual saved Book after the declared cut;
 /// it does not search for a favorable price or create any native/journal receipt.</summary>
 public static ValueTask<RamPreparedRecoveryQuoteReceipt> ApplyFirstPreparedQuoteAsync(RamRetainedFinancialRecoveryBinding binding,
  RamRetainedServiceComposition composition,WorkerPinnedFile preparedPayload,long lastProcessedSourceOrdinal,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();var payload=ReadPreparedPayload(preparedPayload);
  if(payload.CausalSource is not null||payload.ReplayRecords.IsDefaultOrEmpty||payload.ReplayRecords.Length>1000000||
   payload.SessionDate!=binding.Source.Session.Date||lastProcessedSourceOrdinal<=0)
   throw new InvalidDataException("RECOVERY.RAM.BOUNDED_DECLARED_BOOK_SOURCE_REQUIRED");
  var row=payload.ReplayRecords.FirstOrDefault(r=>r.Ordinal>lastProcessedSourceOrdinal&&r.Kind==BacktestingPreparedReplayKind.Book)
   ??throw new InvalidDataException("RECOVERY.RAM.GENUINE_CONTINUATION_BOOK_REQUIRED");
  var instrument=payload.Instruments.Single(i=>i.Contract==binding.Contract);
  var quoteTime=ReplayInputMerge.ClockInstant(row.AvailableNs).UtcDateTime;
  if(row.InstrumentId!=instrument.InstrumentId||row.PublisherId==0||row.Bids.IsDefaultOrEmpty||row.Asks.IsDefaultOrEmpty||
   quoteTime!=binding.RecoveryBusinessUtc||composition.Services.BusinessClock.GetUtcNow().UtcDateTime!=quoteTime||
   row.Bids[0].Quantity<=0||row.Asks[0].Quantity<=0)
   throw new InvalidDataException("RECOVERY.RAM.EXACT_CURRENT_GENUINE_QUOTE_REQUIRED");
  static decimal Price(EsDailyNumber value)=>decimal.Parse(value.ExactText??throw new InvalidDataException("Prepared exact price required."),NumberStyles.Number,CultureInfo.InvariantCulture);
  var bid=Price(row.Bids[0].Price);var ask=Price(row.Asks[0].Price);if(bid<=0||ask<bid)throw new InvalidDataException("RECOVERY.RAM.INVALID_PREPARED_BOOK");
  var source=$"{composition.EmulatorClock.IsolationScope}/Databento/GLBX.MDP3/{row.PublisherId}/{row.InstrumentId}/PreparedHistorical";
  var quote=new EmulatorQuote(binding.Contract,bid,ask,checked((int)row.Bids[0].Quantity),checked((int)row.Asks[0].Quantity),
   DateTime.UnixEpoch.AddTicks(row.EventNs/100),composition.EmulatorClock.RunGeneration,row.Ordinal,source);
  var matched=composition.Ledger.PublishBacktestingQuote(composition.EmulatorClock,quote);
  return ValueTask.FromResult(new RamPreparedRecoveryQuoteReceipt(preparedPayload,lastProcessedSourceOrdinal,row.Ordinal,row.OriginalSequence,row.EventNs,row.AvailableNs,quote,matched){Classification=payload.Classification});
 }

 /// <summary>Cold pinned-input read through the normal prepared-input JSON contract.
 /// Supports recorded string and numeric enum encodings without changing source values or selecting a quote.</summary>
 public static BacktestingPreparedSessionPayload ReadPreparedPayload(WorkerPinnedFile preparedPayload)
 {
  RamRecoveryFiles.Verify(preparedPayload);
  var bytes=RamRecoveryFiles.Read(preparedPayload.Path,67108864);WorkerV2Files.RejectDuplicateProperties(bytes);
  return JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(bytes,PreparedJson)
   ??throw new InvalidDataException("RECOVERY.RAM.SAVED_PREPARED_PAYLOAD_REQUIRED");
 }
}
