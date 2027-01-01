using TomasAI.IFM.Application.Storage.EventSourceDb;
using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace Ifm.SnapshotRamQualificationRunner;
public static partial class Program
{
 sealed record StoneXSourceCut(long Ordinal,int SignedContracts,decimal Cash,int Orders,decimal? Entry,string? OpeningBlock,EsDailyPositionMonitoring? Protection,int[] ClosingQuantities,bool[] Filled,Guid? GrantId,Guid? FinancialOwnerGeneration,long BrokerOwnerEpoch);
 static async Task<int> StoneXMonitorAsync(CancellationToken token)
 {
  var reentry=invocation.Mode=="stonex-reentry";
  var payload=Read<BacktestingPreparedSessionPayload>(invocation.PreparedPayload);var saved=Read<BacktestingPreparedSavedConfiguration>(invocation.PreparedConfiguration);var setup=Read<BacktestingPreparedFinancialHostSetup>(invocation.FinancialSetup);
  if(payload.SessionDate!=saved.SelectedSessionDate||payload.SessionDate!=setup.Deployment.Request.SessionId.Date||!saved.SelectedStrategies.SequenceEqual(["MorningBear"])||payload.Classification!=BacktestingPreparedSourceClassification.SyntheticControlled||payload.ReplayRecords.Length!=(reentry?20:13)||setup.FinancialSettings.CapitalPolicyVersion!=EsDailyCapitalPolicy.StoneXVersion)throw new InvalidDataException("STONEX.MONITOR.EXACT_CONTROLLED_INPUT_REQUIRED");
  var prepared=new BacktestingPreparedResidentContext(invocation.PreparedSessionId,saved.Definition.ProfileId,saved.Definition.Revision,payload.SessionDate,invocation.PreparedPayload.Sha256,payload,invocation.PreparedPayload.Bytes,saved.Definition);
  var run=new BacktestingResidentRunContext(invocation.RunId,invocation.Generation,prepared.PreparedSessionId,prepared.Revision,["MorningBear"],new BacktestingStartInput(Guid.NewGuid(),payload.SessionDate,payload.SessionDate,setup.FinancialSettings.InitialCapitalUsd,invocation.PreparedPayload.Sha256,invocation.PreparedConfiguration.Sha256)){SourceEpoch=invocation.SourceEpoch,Results=new RuntimeResults(),MaximumResultBytes=reentry?33554432:16777216};
  var authorization=new BacktestingPreparedRamMonitoringQualificationAuthorization(run.RunId,run.SourceEpoch,run.PreparedSessionId,BacktestingPreparedFinancialAdmission.PackageIdentity(),prepared.PayloadSha256,DateTimeOffset.UtcNow.AddMinutes(3));
  var creator=new BacktestingPreparedRamNormalGraphCreator(setup,executionReleased:true);financialEntered=true;var watch=Stopwatch.StartNew();
  var owned=await creator.CreateMonitoringQualificationGraphAsync(prepared,run,new(true,setup.FinancialSettings,Host:setup),authorization,token);retainedOwner=owned.Graph.Owner;var cuts=new List<StoneXSourceCut>();
  var audit=owned.Get<IEsDailySnapshotDecisionSink>() as EsDailyBoundedAuditSink??throw new InvalidOperationException("Actual bounded audit sink required.");
  // RAM-only observer; no close/reduce call, SQL, protection mutation or authored fill.
  owned.BindSourceBoundary(async(handle,ordinal,ct)=>{var owner=await handle.Broker.ReadSubmissionOwnershipAsync(ct);var ledger=await handle.Broker.ReadSubmissionCoverageAsync(owner.OwnerEpoch,10000,ct);var position=ledger.Account.Positions.SingleOrDefault();cuts.Add(new(ordinal,position?.SignedQuantity??0,ledger.Account.CashBalance,ledger.Orders.Length,position?.AveragePrice,handle.Paper.OpeningBlockReason,handle.Paper.ReadRamProtection(),ledger.Orders.Where(o=>o.Request.IsClosing).Select(o=>o.Request.Legs.Single().SignedQuantity).ToArray(),ledger.Orders.Select(o=>o.Filled).ToArray(),handle.Paper.ActiveGrant?.GrantId,handle.Paper.ActiveGrant?.OwnerGeneration,owner.OwnerEpoch));});
  var runner=new BacktestingTypedPreparedWorkflowRunner(prepared);var graph=owned.Graph;var scope=new BacktestingResidentFinancialScope(run,runner,graph.Financial,graph.Source,graph.Owner,graph.Limits);retainedOwner=scope;
  BacktestingResidentRunResult calculation;try{calculation=await scope.RunAsync(token);}catch{try{Write("stonex-source-cuts.json",cuts);}catch{}throw;}Write("stonex-source-cuts.json",cuts);Write("stonex-calculation.json",calculation);
  StoneXSourceCut Cut(int ordinal)=>cuts.Single(x=>x.Ordinal==ordinal);void Demand(bool valid,string reason){if(!valid)throw new InvalidOperationException("STONEX.MONITOR."+reason);}
  var transactions=owned.Get<IPostgresEventTransaction>();bool duplicateUnchanged;
  var actualGrant=owned.Paper.ActiveGrant??throw new InvalidOperationException("Actual active financial grant required before completion.");
  const string financialProofSql="SELECT jsonb_build_object('receipts',(SELECT coalesce(jsonb_agg(to_jsonb(r) ORDER BY operation_id::text),'[]'::jsonb) FROM portfolio_financial.financial_operation_receipt r WHERE portfolio_id=$1),'transactions',(SELECT coalesce(jsonb_agg(to_jsonb(t) ORDER BY transaction_id),'[]'::jsonb) FROM portfolio_financial.ledger_transaction t WHERE portfolio_id=$1 AND book_id=$2),'journals',(SELECT coalesce(jsonb_agg(to_jsonb(j) ORDER BY journal_id),'[]'::jsonb) FROM portfolio_financial.ledger_journal j WHERE portfolio_id=$1 AND book_id=$2))::text;";
  async Task<string> FinancialRows()=> (string)(await transactions.ExecuteAsync((db,ct)=>db.ScalarAsync(financialProofSql,[actualGrant.PortfolioId,actualGrant.BookId],ct)))!;
  using(owned.Source.EnterCurrentFrame()){
   // Compare only this portfolio's material financial facts. Ordinary asynchronous
   // audit appends may continue; their global event-log head is irrelevant here.
   var before=await FinancialRows();await owned.Paper.ReconcileReplayFillsAsync(token);var after=await FinancialRows();duplicateUnchanged=before==after;
   Write("stonex-duplicate-financial-proof.json",new{actualGrant.PortfolioId,actualGrant.BookId,Unchanged=duplicateUnchanged,
    Before=JsonSerializer.Deserialize<JsonElement>(before),After=JsonSerializer.Deserialize<JsonElement>(after),GlobalAuditDrainRequired=false});
  }
  Write("stonex-audit-before-completion.json",new{Status=audit.Status,ElapsedMilliseconds=watch.Elapsed.TotalMilliseconds});
  try{await scope.CompleteAsync(token);}
  catch{try{Write("stonex-audit-completion-failure.json",new{Status=audit.Status,ElapsedMilliseconds=watch.Elapsed.TotalMilliseconds});SaveRuntimeResults((RuntimeResults)run.Results!,run.MaximumResultBytes);}catch{}throw;}
  var evidence=owned.Paper.ReplayEvidence??throw new InvalidOperationException("Actual retired owner evidence required.");

  var readScope=new FinancialReadScope{PortfolioId=evidence.Grant.PortfolioId,FundId=evidence.Grant.FundId,Access=new("StoneXAutomaticReadback",["LedgerRead"],[evidence.Grant.PortfolioId])};var query=new FinancialQueryStore(transactions,timeProvider:owned.Clock);
  var financial=await query.ReadObserverSnapshotAsync(readScope,new(payload.SessionDate,payload.SessionDate),token);var trial=await query.ReadAsync(readScope with{FundId=null},new GetTrialBalanceRequest(),token);var capacity=await query.ReadAsync(readScope with{FundId=null},new GetCapacityUsageRequest(),token);






  // A normally completed, actually flat allocation is retired before fixture assertions.
  // CompleteAsync refuses pending/open effects; those still retain the original owner.
  try{Write("stonex-financial-evidence.json",new{Evidence=evidence,Financial=financial,Trial=trial,Capacity=capacity,DuplicateReconciliationUnchanged=duplicateUnchanged});SaveRuntimeResults((RuntimeResults)run.Results!,run.MaximumResultBytes);}
  finally{await scope.DisposeAsync();financialEntered=false;retainedOwner=null;}
  var auditStatus=audit.Status;Write("stonex-audit-status.json",auditStatus);
  Demand(auditStatus.Dropped==0&&auditStatus.AppendUnconfirmed==0&&auditStatus.DeliveryUnconfirmed==0&&auditStatus.RetainedItems==0&&auditStatus.Finalized==((RuntimeResults)run.Results!).Batches.Count*4,"ALL_SNAPSHOT_AUDIT_FACTS_MUST_FINALIZE_WITHOUT_DROPS");
  Demand(scope.FinancialStatus.ReleaseQualified,"ACTUAL_FINANCIAL_JOIN_REQUIRED");
  Demand(duplicateUnchanged,"DUPLICATE_RECONCILE_MUST_NOT_POST");
  Demand(evidence.Retired&&evidence.Broker.Orders.Length==(reentry?5:3)&&evidence.Broker.Orders.All(o=>o.Filled&&!o.Cancelled)&&evidence.Broker.Account.Positions.Length==0,"RETIRED_FLAT_WITH_MATCHED_ORDERS_REQUIRED");
  Demand(financial.Value is not null&&financial.Value.Balances.AvailableCash==evidence.Broker.Account.CashBalance&&trial.Value?.Balanced==true&&capacity.Value is not null&&capacity.Value.Scopes.All(c=>c.Held==0&&c.Working==0&&c.Position==0),"DURABLE_CASH_BALANCED_TRIAL_AND_RELEASED_CAPACITY_REQUIRED");
  var opening=Cut(6);var warning=Cut(7);var reduction=Cut(8);var reduced=Cut(9);
  Demand(opening.SignedContracts==-15&&opening.Orders==1&&opening.Entry==5992.5m&&opening.Protection is{ExitReason:null},"ACTUAL_OPEN15_REQUIRED");
  Demand(warning.SignedContracts==-15&&warning.Orders==1&&warning.Protection is{ExitReason:null},"WARNING_MUST_LATCH_WITHOUT_SAME_FRAME_REDUCTION");
  Demand(reduction.SignedContracts==-15&&reduction.ClosingQuantities.SequenceEqual([1])&&!reduction.Filled.Last(),"AUTOMATIC_NEXT_FRAME_REDUCTION_REQUIRED");
  Demand(reduced.SignedContracts==-14&&reduced.Entry==opening.Entry&&reduced.Cash==249052.46m&&reduced.OpeningBlock is not null,"ACTUAL_PARTIAL_FILL_AND_OPENING_BLOCK_REQUIRED");
  Demand(reduced.Protection is{} p&&opening.Protection is{} initial&&p.ExecutionId==initial.ExecutionId&&p.FillPrice==initial.FillPrice&&p.Stop==initial.Stop,"PROTECTION_MUST_SURVIVE_REDUCTION");
  if(reentry){
   var stop=Cut(10);var firstFlat=Cut(12);var nextPending=Cut(15);var nextFilled=Cut(16);var nextOpen=Cut(17);var nextExit=Cut(18);var final=Cut(20);
   Demand(stop.Protection?.ExitReason=="PLAN.ES_DAILY.TRAILING_DRAWDOWN"&&stop.SignedContracts==-14&&stop.ClosingQuantities.SequenceEqual([1,14]),"AUTOMATIC_DD1750_FIRST_CLOSE_REQUIRED");
   Demand(firstFlat.SignedContracts==0&&firstFlat.Cash==223821.80m&&firstFlat.OpeningBlock is null,"LOSING_TRADE_MUST_COMPLETE_FLAT_WITHOUT_DAY_LOCK");
   Demand(nextPending.Orders==4&&nextPending.SignedContracts==0&&nextPending.OpeningBlock=="TradeSubmissionPending","NEW_WAVE_MUST_USE_NORMAL_PENDING_HANDOFF");
   Demand(nextFilled.SignedContracts==-13&&nextFilled.Entry==6020.5m&&nextFilled.Cash==223793.33m&&nextOpen.Protection is{ExitReason:null},"CURRENT_LOWER_CASH_MUST_FUND_THIRTEEN_CONTRACTS");
   Demand(opening.GrantId==firstFlat.GrantId&&opening.GrantId==nextOpen.GrantId&&opening.FinancialOwnerGeneration==nextOpen.FinancialOwnerGeneration&&opening.BrokerOwnerEpoch==nextOpen.BrokerOwnerEpoch,"REENTRY_MUST_KEEP_ORIGINAL_GRANT_AND_OWNER");
   Demand(nextOpen.Protection!.ExecutionId!=opening.Protection!.ExecutionId,"SECOND_POSITION_MUST_HAVE_NEW_EXECUTION_PROTECTION");
   Demand(nextExit.Protection?.ExitReason=="PLAN.ES_DAILY.NATIVE_EXTENSION"&&nextExit.Protection.ExitOrdinal==payload.ReplayRecords.Count(r=>r.Kind==BacktestingPreparedReplayKind.Trade&&r.Ordinal<=18)&&nextExit.Protection.ExitNs==payload.ReplayRecords.Single(r=>r.Ordinal==18).EventNs&&nextExit.SignedContracts==-13&&nextExit.ClosingQuantities.SequenceEqual([1,14,13]),"SECOND_STRATEGY_EXTENSION_MUST_CLOSE_REMAINING_THIRTEEN");
   Demand(final.SignedContracts==0&&final.Cash==233677.36m&&final.OpeningBlock is null,"SECOND_TRADE_MUST_COMPLETE_FLAT");
   var openings=evidence.Broker.Orders.Where(o=>!o.Request.IsClosing).ToArray();
   Demand(openings.Length==2&&openings.Select(o=>o.Request.Legs.Single().SignedQuantity).SequenceEqual([-15,-13])&&openings.Select(o=>o.Identity!.GrantId).All(id=>id==actualGrant.GrantId)&&openings.Select(o=>o.Identity!.TradeId).Distinct().Count()==2,"TWO_DISTINCT_TRADES_MUST_USE_SAME_COMMITTED_AUTHORITY");
   Demand(calculation.Data.GetProperty("BusinessDecisionCounts").GetProperty("RiskApproved").GetInt32()==2,"BOTH_ENTRIES_MUST_PASS_ACTUAL_FIVE_OPERATOR_WORKFLOW");
  }else{
   var exit=Cut(11);var flat=Cut(12);
   Demand(exit.Protection?.ExitReason=="PLAN.ES_DAILY.NATIVE_EXTENSION"&&exit.Protection.ExitOrdinal==payload.ReplayRecords.Count(r=>r.Kind==BacktestingPreparedReplayKind.Trade&&r.Ordinal<=11)&&exit.Protection.ExitNs==payload.ReplayRecords.Single(r=>r.Ordinal==11).EventNs&&exit.SignedContracts==-14&&exit.ClosingQuantities.SequenceEqual([1,14]),"STRATEGY_GENERATED_EXTENSION_CLOSE_REQUIRED");
   Demand(flat.SignedContracts==0&&flat.Cash==257421.80m,"ACTUAL_FULL_CLOSE_FILL_REQUIRED");
  }
  Write("stonex-monitor-result.json",new{Contract=reentry?"StoneX.NormalCache.SameGrantReentry.v1":"StoneX.AutomaticMonitor.FullNormalHarness.v1",Qualified=true,run.RunId,run.SourceEpoch,AutomaticReduction=true,StrategyGeneratedExit=evidence.ExitReason,FinalCash=evidence.Broker.Account.CashBalance,InitialContracts=15,ReducedContracts=14,SameGrantReentry=reentry,NextTradeContracts=reentry?13:(int?)null,FirstFlatCash=reentry?223821.80m:(decimal?)null,ElapsedMilliseconds=watch.Elapsed.TotalMilliseconds,FinancialStatus=scope.FinancialStatus,FullCrashRecoveryQualified=false,DevelopmentStarted=false,SourceClassification="SyntheticControlled",DirectReductionOrCloseCalls=false,CurrentRecoveryReceiptGranted=false,Access=access!.Snapshot()});return 0;
 }
}
