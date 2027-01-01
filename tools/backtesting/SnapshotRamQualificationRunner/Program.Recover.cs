using Microsoft.Extensions.Logging;
using Ifm.SnapshotFinancialRamRecoveryHost;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
namespace Ifm.SnapshotRamQualificationRunner;
public static partial class Program
{
 static async Task<int> RecoverAsync(CancellationToken token)
 {
  if(invocation.OriginalSetupExport is not{} setupPin||invocation.PhysicalExclusion is not{} excludedPin||invocation.Cut is not{} cut)
   throw new InvalidDataException("RAM.RECOVERY.EXACT_ORIGINAL_SETUP_AND_EXCLUSION_REQUIRED");
  var original=Read<RamSetupExport>(setupPin);
  if(original.Contract!="RAM.ActualDurableCloseSetup.v1"||original.OriginalRunId!=invocation.RunId||original.SourceEpoch!=invocation.SourceEpoch||
   original.PreparedSessionId!=invocation.PreparedSessionId||original.Cut!=cut||original.CurrentPackageIdentity!=BacktestingPreparedFinancialAdmission.PackageIdentity()||
   invocation.Generation<=original.OriginalGeneration||invocation.PreparedPayload!=original.PreparedPayload)
   throw new InvalidDataException("RAM.RECOVERY.ORIGINAL_PACKAGE_SOURCE_REQUIRED");
  var payload=Read<BacktestingPreparedSessionPayload>(original.PreparedPayload);
  var nextBook=payload.ReplayRecords.FirstOrDefault(r=>r.Ordinal>original.LastSourceOrdinal&&r.Kind==BacktestingPreparedReplayKind.Book);
  var business=cut==BacktestingPreparedRamRecoverySetupCut.AcceptedClosePendingFill
   ?ReplayInputMerge.ClockInstant(nextBook?.AvailableNs??throw new InvalidOperationException("No real future Book row.")).UtcDateTime:original.BusinessUtc;
  var binding=new RamRetainedFinancialRecoveryBinding(original.OriginalRunId,original.PortfolioId,original.FundId,original.BookId,original.Account,
   original.ContractId,original.GrantId,original.OwnerGeneration,original.Lane,original.OriginalBrokerOwnerEpoch,original.BrokerCommitRevision,
   original.OpeningOperationId,original.OpeningDecisionId,original.OpeningOrderId,original.TradeId,Guid.NewGuid(),original.CloseDecisionId,original.OwnerGeneration,
   business,original.Source,original.OriginalLedger,original.OriginalGrant,original.OriginalProfile,original.OriginalReservation,excludedPin,
   [original.OriginalSubmitter],original.OriginalCheckpoint,original.OriginalClose);
  binding.RequireOriginalPinsAndPhysicalExclusion();
  var configuration=Read<Dictionary<string,string?>>(original.PrivateConfiguration,1048576);
  var settings=Read<BacktestingNormalFinancialSettings>(original.ActualSettings,1048576);
  var profile=Read<EsDailySingleActorExecutionProfile>(original.OriginalProfile,1048576);
  Write("actual-recovery-binding.json",binding);
  // Preserve the original data/ledger scope; successor admission generation and broker owner fence advance independently.
  var clock=new ReplayTimeProvider(new DateTimeOffset(business),new(original.OriginalRunId,original.OriginalGeneration));
  var barrier=new ReplayCausalBarrier(clock.Identity);var work=new ReplayCausalWorkRegistry(clock,barrier);
  work.RequireFrames();var root=barrier.BeginFrame(clock.Identity,1);var frame=work.EnterRoot(root);
  var scheduler=new ReplayBusinessScheduler(clock,barrier,work);
  using var logs=LoggerFactory.Create(builder=>builder.SetMinimumLevel(LogLevel.Information));
  financialEntered=true;
  var composition=await RamRetainedServiceComposition.CreateAsync(binding,configuration,settings,original.LiveLedgerPath,clock,scheduler,work,
   logs.CreateLogger("RamRetainedRecovery"),token);retainedOwner=new{Composition=composition,Clock=clock,Scheduler=scheduler,Work=work,Barrier=barrier,Root=root,Frame=frame};
  Func<CancellationToken,ValueTask<RamPreparedRecoveryQuoteReceipt>>? quote=cut==BacktestingPreparedRamRecoverySetupCut.AcceptedClosePendingFill
   ?ct=>RamRetainedRecoveryRuntime.ApplyFirstPreparedQuoteAsync(binding,composition,original.PreparedPayload,original.LastSourceOrdinal,ct):null;
  var result=await RamRetainedRecoveryRuntime.RunAsync(binding,composition,profile,cut,quote,Path.Combine(invocation.OutputDirectory,"recovery"),token);
  root.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(token);
  frame.Dispose();scheduler.Dispose();financialEntered=false;retainedOwner=null;
  Write("recovery-completed.json",new{Result=result,Access=access!.Snapshot(),FullCrashRecoveryQualified=false,DevelopmentStarted=false});
  return 0;
 }
}
