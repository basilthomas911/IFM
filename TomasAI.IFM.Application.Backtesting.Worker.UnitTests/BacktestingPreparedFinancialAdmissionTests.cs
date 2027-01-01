using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class BacktestingPreparedFinancialAdmissionTests
{
 [Fact]public void CurrentPackageRosterPinsRunStorageTransportAndActualActorQueueCode()
 {
  var names=BacktestingPreparedFinancialAdmission.PackageModuleNames();
  Assert.Equal(19,names.Length);
  foreach(var name in new[]{"TomasAI.IFM.Application.Storage","TomasAI.IFM.Framework.Storage",
   "TomasAI.IFM.Framework.Messaging.Nats","NATS.Client.JetStream","TomasAI.IFM.Application.Backtesting",
   "TomasAI.IFM.Application.EventModelActor","TomasAI.IFM.Application.EventSourcing","TomasAI.IFM.Application.EventSourcing.Persistence",
   "TomasAI.IFM.Shared","TomasAI.IFM.Application.EventProjector"})Assert.Contains(name,names);
  Assert.Equal(names.Order(StringComparer.OrdinalIgnoreCase).ToArray(),names);
  Assert.Equal("IFM.PreparedFinancialAdmission.Modules.v2",BacktestingPreparedFinancialAdmission.ModuleIdentityContract);
 }
 [Fact]public async Task UnreleasedProfileFailsBeforeReadingSetupFilesOrAllocatingOwners()
 {
  var allocated=0;
  async Task Invoke(){await BacktestingPreparedFinancialAdmission.RequireAsync(null!,false,default);allocated++;}
  var failure=await Assert.ThrowsAsync<BacktestingControlFailure>(Invoke);
  Assert.Contains("EXECUTION_NOT_RELEASED",failure.Message);Assert.Equal(0,allocated);
 }
 [Fact]public void OrdinaryHostConfigurationDoesNotReleaseFinancialExecutionByDefault()
 {
  var setup=new BacktestingResidentFinancialSetup();Assert.False(setup.Enabled);Assert.Null(setup.Host);
 }
 [Fact]public void OldSourceOrPackageEvidenceCannotAuthorizeTheNewRamProfile()
 {
  var current="current-package";
  Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedFinancialAdmission.RequireReceipt(
   new("IN05-S.Q",true,"old-package",EsDailyRamSourceKind.PreparedHistorical),current));
  Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedFinancialAdmission.RequireReceipt(
   new("IN05-S.Q",true,current,EsDailyRamSourceKind.LiveNative),current));
  Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedFinancialAdmission.RequireReceipt(
   new("IN00",true,current,EsDailyRamSourceKind.PreparedHistorical),current));
 }
 [Fact]public void PrivateProfileKeepsProtectionOwnerAndReplacesDuplicatePreparationProducer()
 {
  var selected=BacktestingPreparedRamNormalGraphCreator.SelectedHostedServices.Select(t=>t.Name).ToArray();
  Assert.Equal(new[]{"EsDailyPaperOwner","DeploymentIdentityEnforcementService"},selected);
  Assert.DoesNotContain("PortfolioDecisionStatePreparationService",selected);
 }
 [Theory]
 [InlineData(0)] [InlineData(3)]
 public void QualificationSetupRejectsUndeclaredCrashCuts(int cut)
 {
  Assert.Throws<ArgumentException>(()=>new BacktestingPreparedRamRecoverySetupAuthorization(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),
   new string('a',64),new string('b',64),(BacktestingPreparedRamRecoverySetupCut)cut,DateTimeOffset.UtcNow.AddMinutes(1)));
 }
 [Theory]
 [InlineData(-1)] [InlineData(11)]
 public void QualificationSetupRejectsExpiredOrUnboundedAuthorization(int minutes)
 {
  Assert.Throws<ArgumentException>(()=>new BacktestingPreparedRamRecoverySetupAuthorization(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),
   new string('a',64),new string('b',64),BacktestingPreparedRamRecoverySetupCut.AcceptedClosePendingFill,DateTimeOffset.UtcNow.AddMinutes(minutes)));
 }
 [Fact] public void QualificationSetupNeverBecomesAnOrdinaryRecoveryReceipt()
 {
  var authorization=new BacktestingPreparedRamRecoverySetupAuthorization(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),
   new string('a',64),new string('b',64),BacktestingPreparedRamRecoverySetupCut.AcceptedClosePendingFill,DateTimeOffset.UtcNow.AddMinutes(1));
  Assert.Equal(BacktestingPreparedRamRecoverySetupCut.AcceptedClosePendingFill,authorization.Cut);
  Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedFinancialAdmission.RequireReceipt(null,new string('a',64)));
 }
}

