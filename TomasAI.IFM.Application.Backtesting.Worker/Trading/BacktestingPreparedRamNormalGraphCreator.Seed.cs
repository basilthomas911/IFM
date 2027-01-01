using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 /// <summary>Prepare once through normal APIs, without issuing a grant or evaluating a market row.
 /// Returns only after the unused preparation graph has joined and stopped. Host owns the sealed DB clone.</summary>
 public async ValueTask<BacktestingPreparedFinancialSeedReceipt> PrepareFinancialSeedAsync(
  BacktestingPreparedResidentContext prepared,BacktestingResidentRunContext setupRun,
  BacktestingResidentFinancialSetup financialSetup,CancellationToken token)
 {
  if(seedReceipt is not null)throw new InvalidOperationException("BACKTEST.FINANCIAL.SEED_CANNOT_PREPARE_FROM_SEED");
  await BacktestingPreparedFinancialAdmission.RequireAsync(input,executionReleased,token).ConfigureAwait(false);
  var state=await StartAllocationAsync(prepared,setupRun,financialSetup,
   ct=>BacktestingPreparedFinancialAdmission.RequireAsync(input,executionReleased,ct),token,true).ConfigureAwait(false);
  try{
   BacktestingPreparedFinancialSeedReceipt receipt;
   using(state.Source!.EnterCurrentFrame()){
    await ActorSystemBootstrap.For(state.Get<IActorSupervisor>()).ActivateAsync(token).ConfigureAwait(false);
    var recipe=Recipe(setupRun,true);
    await StartFinancialBridgesAsync(state,recipe).ConfigureAwait(false);
    var (deployment,ready)=await PrepareFinancialBaselineAsync(state,prepared,recipe,token).ConfigureAwait(false);
    var scope=EsDailyParameterScopeModel.Create(state.Replay!.Account,recipe.FundId,recipe.PortfolioId);
    var owning=await state.Get<IParameterSetsApi>().AssignedEsDailyBundleAsync(scope,token).ConfigureAwait(false);
    if(!owning.Success||owning.Value is not{Failure:AssignedEsDailyBundleFailure.None,Assignment:{Enabled:true} assignment,
      Root:{Status:ParameterVersionStatus.Published,Parameters:EsDailyPortfolioParameterValue} root}||
      root.Reference!=assignment.Reference||root.Reference.SetId!=setupRun.RunId)
     throw new InvalidDataException("BACKTEST.FINANCIAL.SEED_ACTUAL_ASSIGNED_ROOT_REQUIRED");
    receipt=new(1,setupRun.RunId,FinancialSeedKey.Compute(input),BacktestingPreparedFinancialAdmission.PackageIdentity(),
     prepared.SessionDate,input.FinancialSettings.Account,recipe.PortfolioId,recipe.FundId,ready.BookId,deployment.Value,
     root.Reference,assignment.Revision,ready.FinancialRevision,ready.CashUsd,true);
    receipt.Require(input);
    await ValidateSeedStateAsync(state,receipt,token).ConfigureAwait(false);
   }
   // Separate no-material-work join; ordinary active Run disposal still requires durable financial retirement.
   await state.Source.JoinUnusedPreparationAsync(token).ConfigureAwait(false);
   await state.Graph!.DisposeAsync().ConfigureAwait(false);
   if(state.Nats is not null)await state.Nats.DisposeAsync().ConfigureAwait(false);
   state.Scheduler!.Dispose();state.Observations!.Dispose();state.Lifetime.Cancel();state.Lifetime.Dispose();
   return receipt;
  }catch(Exception error){state.Failure=error.GetType().Name;throw new BacktestingResidentFinancialScopeCreationFailure(
   "BACKTEST.FINANCIAL.SEED_PREPARATION_RETAINED",state,error);}
 }
 async Task ValidateSeedStateAsync(Allocation state,BacktestingPreparedFinancialSeedReceipt receipt,CancellationToken token)
 {
  receipt.Require(input);
  var authority=await state.Get<FinancialAuthorityPreparationStore>().ReadAsync(receipt.PortfolioId,token).ConfigureAwait(false);
  var broker=state.Get<EmulatorLedger>();var account=broker.Snapshot();var ownership=broker.ReadSubmissionOwnership();
  if(state.Financial is not null||state.Get<EsDailyPaperOwner>().ActiveGrant is not null||state.Replay!.Plan is not null||
   !account.Complete||account.AccountAlias!=receipt.AccountAlias||account.CashBalance!=receipt.InitialCash||
   account.Positions.Any(p=>p.SignedQuantity!=0)||ownership.ExclusiveOwnerActive||
   authority.Book.BookId!=receipt.BookId||authority.Revision!=receipt.FinancialRevision||authority.State!="Active"||
   !authority.Book.MigrationQualified||authority.AvailableCash.GetValueOrDefault(receipt.FundId)!=receipt.InitialCash)
   throw new InvalidDataException("BACKTEST.FINANCIAL.SEED_CASH_OR_OWNER_NOT_CLEAN");
  // Cold read-only preparation seal, never a per-snapshot or per-market-row query.
  var clean=await state.Get<IPostgresEventTransaction>().ExecuteReadOnlySnapshotAsync(async(db,ct)=>
   Convert.ToBoolean(await db.ScalarAsync("""
    SELECT NOT EXISTS(SELECT 1 FROM portfolio.fund_order)
     AND NOT EXISTS(SELECT 1 FROM portfolio_financial.emulator_order)
     AND NOT EXISTS(SELECT 1 FROM portfolio_financial.capacity_reservation)
     AND NOT EXISTS(SELECT 1 FROM portfolio_financial.financial_encumbrance)
     AND (SELECT COUNT(*) FROM portfolio_financial.ledger_journal)=1;
    """,[],ct).ConfigureAwait(false)),token).ConfigureAwait(false);
  if(!clean)throw new InvalidDataException("BACKTEST.FINANCIAL.SEED_HAS_TRADING_HISTORY");
  if(state.SeedPublication is not null){
   var original=await state.Get<EsDailyDeploymentStore>().ReadAsync(new(receipt.DeploymentId),token).ConfigureAwait(false)
    ??throw new InvalidDataException("BACKTEST.FINANCIAL.SEED_ORIGINAL_DEPLOYMENT_MISSING");
   state.SeedPublication.Bind(original);
  }
  var scope=EsDailyParameterScopeModel.Create(receipt.AccountAlias,receipt.FundId,receipt.PortfolioId);
  var owning=await state.Get<IParameterSetsApi>().AssignedEsDailyBundleAsync(scope,token).ConfigureAwait(false);
  if(!owning.Success||owning.Value is not{Failure:AssignedEsDailyBundleFailure.None,Assignment:{Enabled:true} assignment,
    Root:{Status:ParameterVersionStatus.Published,Parameters:EsDailyPortfolioParameterValue} root}||
    root.Reference!=receipt.Root||assignment.Revision!=receipt.AssignmentRevision||
    ((EsDailyPortfolioParameterValue)root.Parameters).Value.SingleActorExecution is not null)
   throw new InvalidDataException("BACKTEST.FINANCIAL.SEED_ASSIGNMENT_OR_PROFILE_CHANGED");
 }
}
