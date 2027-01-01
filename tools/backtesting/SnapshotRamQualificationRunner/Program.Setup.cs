using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
namespace Ifm.SnapshotRamQualificationRunner;
public static partial class Program
{
 static (BacktestingPreparedResidentContext Prepared,BacktestingResidentRunContext Run,BacktestingPreparedFinancialHostSetup Setup) LoadRun()
 {
  var payload=Read<BacktestingPreparedSessionPayload>(invocation.PreparedPayload);
  var saved=Read<BacktestingPreparedSavedConfiguration>(invocation.PreparedConfiguration);
  var setup=Read<BacktestingPreparedFinancialHostSetup>(invocation.FinancialSetup);
  if(payload.SessionDate!=saved.SelectedSessionDate||payload.SessionDate!=setup.Deployment.Request.SessionId.Date||
   saved.SelectedStrategies.Length!=1||saved.SelectedStrategies[0]!="MorningBull"||payload.Classification!=BacktestingPreparedSourceClassification.SyntheticControlled)
   throw new InvalidDataException("RAM.QUALIFICATION.EXACT_CONTROLLED_MORNING_BULL_REQUIRED");
  var prepared=new BacktestingPreparedResidentContext(invocation.PreparedSessionId,saved.Definition.ProfileId,saved.Definition.Revision,
   payload.SessionDate,invocation.PreparedPayload.Sha256,payload,invocation.PreparedPayload.Bytes,saved.Definition);
  var start=new BacktestingStartInput(Guid.NewGuid(),payload.SessionDate,payload.SessionDate,setup.FinancialSettings.InitialCapitalUsd,
   invocation.PreparedPayload.Sha256,invocation.PreparedConfiguration.Sha256);
  var run=new BacktestingResidentRunContext(invocation.RunId,invocation.Generation,prepared.PreparedSessionId,prepared.Revision,
   ["MorningBull"],start){SourceEpoch=invocation.SourceEpoch,Results=new RuntimeResults()};
  return(prepared,run,setup);
 }
 static async Task<int> SetupAsync(CancellationToken token)
 {
  if(invocation.Cut is not{} cut)throw new InvalidDataException("RAM.QUALIFICATION.DECLARED_CLOSE_CUT_REQUIRED");
  var (prepared,run,setup)=LoadRun();
  var settings=new BacktestingResidentFinancialSetup(true,setup.FinancialSettings,Host:setup);
  var authorization=new BacktestingPreparedRamRecoverySetupAuthorization(run.RunId,run.SourceEpoch,run.PreparedSessionId,
   BacktestingPreparedFinancialAdmission.PackageIdentity(),prepared.PayloadSha256,cut,DateTimeOffset.UtcNow.AddMinutes(5));
  var creator=new BacktestingPreparedRamNormalGraphCreator(setup,executionReleased:true);
  financialEntered=true;
  var actual=await creator.CreateRecoveryQualificationGraphAsync(prepared,run,settings,authorization,token);
  retainedOwner=actual;
  var frozen=false;
  actual.BindSourceBoundary(async(handle,ordinal,materialToken)=>
  {
   var position=handle.Paper.ReadWaveFinancialInput();
   if(position.ClosingOperationId is null||frozen)return;
   var candidate=cut==BacktestingPreparedRamRecoverySetupCut.AcceptedClosePendingFill
    ?position.PositionState==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime.EsDailyWavePositionState.ClosingAdjustmentPending
    :position.PositionState==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime.EsDailyWavePositionState.Flat;
   if(!candidate)return;
   frozen=true;await ExportCutAsync(handle,ordinal,cut,materialToken);
   await Task.Delay(Timeout.InfiniteTimeSpan); // Physical exclusion is parent-owned; never dispose/retire this retained cut.
  });
  var runner=new BacktestingTypedPreparedWorkflowRunner(prepared);
  var scope=new BacktestingResidentFinancialScope(run,runner,actual.Graph.Financial,actual.Graph.Source,actual.Graph.Owner,actual.Graph.Limits);
  retainedOwner=scope;
  await scope.RunAsync(token);
  throw new InvalidOperationException("RAM.QUALIFICATION.REQUESTED_DURABLE_CLOSE_CUT_NOT_OBSERVED");
 }
}
