using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using Ifm.SnapshotFinancialRamRecoveryHost;
namespace Ifm.SnapshotRamQualificationRunner;
public static partial class Program
{
 static async Task ExportCutAsync(BacktestingPreparedRamQualificationGraph actual,long ordinal,BacktestingPreparedRamRecoverySetupCut cut,CancellationToken token)
 {
  var grant=actual.Paper.ActiveGrant??throw new InvalidOperationException("Actual standing grant required.");
  var owner=await actual.Broker.ReadSubmissionOwnershipAsync(token);
  var coverage=await actual.Broker.ReadSubmissionCoverageAsync(owner.OwnerEpoch,100000,token);
  var open=coverage.Orders.Single(o=>!o.Request.IsClosing&&o.Filled&&o.Identity?.GrantId==grant.GrantId);
  var close=coverage.Orders.Single(o=>o.Request.IsClosing&&o.Identity?.GrantId==grant.GrantId);
  if(!coverage.Account.Complete||open.FilledUnits!=1||close.Cancelled||close.Filled!=(cut==BacktestingPreparedRamRecoverySetupCut.CloseFilledAcknowledgementLost))
   throw new InvalidOperationException("RAM.QUALIFICATION.ACTUAL_DECLARED_CLOSE_CUT_REQUIRED");
  var sources=actual.Get<IEventSourceActorDbContext>().DbReader;
  var opening=await EsDailyExecutionEventStore.FindReservationAsync(sources,grant.Lane,Guid.Empty,open.Request.OperationId,token);
  var closing=await EsDailyExecutionEventStore.FindReservationAsync(sources,grant.Lane,Guid.Empty,close.Request.OperationId,token);
  var state=await EsDailyExecutionEventStore.LoadCommittedAsync(sources,grant.Lane,token);
  var now=actual.Clock.GetUtcNow().UtcDateTime;
  var checkpoint=state.CaptureCheckpoint(EsDailyTradeExecutionCommandState.SourceStream(grant.Lane),now);
  var assignment=await actual.Get<IParameterSetsApi>().AssignedEsDailyBundleAsync(EsDailyParameterScopeModel.Create(grant.AccountAlias,grant.FundId,grant.PortfolioId),token);
  if(!assignment.Success||assignment.Value?.Root?.Parameters is not EsDailyPortfolioParameterValue root||root.Value.SingleActorExecution is not{} profile)
   throw new InvalidOperationException("RAM.QUALIFICATION.ACTUAL_PUBLISHED_PROFILE_REQUIRED");
  var head=actual.Ledger.ReadCommittedCheckpointStatus();
  var ledgerPath=head.Status.EffectivePath??throw new InvalidOperationException("Actual persisted emulator store required.");
  var ledger=CopyPinned(ledgerPath,"original-ledger.json");var after=actual.Ledger.ReadCommittedCheckpointStatus();
  if(head!=after||head.Status.PendingCommit||head.Status.CommitRevision!=coverage.CommitRevision)
   throw new InvalidOperationException("RAM.QUALIFICATION.STABLE_ORIGINAL_LEDGER_HEAD_REQUIRED");
  var exported=new RamSetupExport("RAM.ActualDurableCloseSetup.v1",actual.Run.RunId,actual.Run.Generation,actual.Run.SourceEpoch,
   actual.Run.PreparedSessionId,cut,ordinal,now,actual.Source.RamSource.Identity,grant.PortfolioId,grant.FundId,grant.BookId,
   grant.AccountAlias,grant.ExactContract,grant.GrantId,grant.OwnerGeneration,grant.Lane,owner.OwnerEpoch,coverage.CommitRevision,
   open.Request.OperationId,open.Identity!.DecisionId,open.Identity.OrderId,open.Identity.TradeId,close.Identity!.DecisionId,
   ledger,Write("original-grant.json",grant),Write("original-profile.json",profile),
   Write("original-opening-proposal.json",opening?.Proposal??throw new InvalidOperationException("Actual opening reservation required.")),
   Write("original-checkpoint.json",checkpoint),Write("original-close.json",new RamRetainedPendingCloseIntent("RAM.RetainedMatchedCloseIntent.v1",close,
    closing?.Proposal??throw new InvalidOperationException("Actual close reservation required."))),
   Write("private-effective-configuration.json",actual.Configuration),Write("actual-settings.json",actual.Settings),ledgerPath,
   WorkerV2Files.CurrentProcess(),invocation.PreparedPayload,BacktestingPreparedFinancialAdmission.PackageIdentity());
  Write("original-broker-coverage.json",coverage);Write("original-protection.json",actual.Paper.ReadRamProtection());Write("setup-export.json",exported);
  Write("setup-cut-ready.json",new{Contract="RAM.DurableCloseCutReady.v1",actual.Run.RunId,Cut=cut,SourceOrdinal=ordinal,
   OriginalSubmitter=exported.OriginalSubmitter,OriginalLedger=exported.OriginalLedger,Close=close,SourceJournalProfileSelected=false,
   StrategyReplay=false,FullCrashRecoveryQualified=false,ParentMustPhysicallyExcludeOriginal=true,Access=access!.Snapshot()});
 }
 static WorkerPinnedFile CopyPinned(string source,string name)
 {
  using var lease=NormalEffectAccess.Begin("owned-file",source,"read");lease?.Fence();var bytes=WorkerV2Files.Read(source,33554432);lease?.Complete();
  var path=WorkerV2Files.Within(invocation.OutputDirectory,Path.Combine(invocation.OutputDirectory,name));
  NormalEffectAccess.Run("owned-file",path,"write",()=>WorkerV2Files.WriteImmutableBytes(path,bytes));return new(path,bytes.LongLength,WorkerV2Files.Hash(bytes));
 }
}
