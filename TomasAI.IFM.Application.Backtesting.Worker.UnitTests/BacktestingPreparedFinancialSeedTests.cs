using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class BacktestingPreparedFinancialSeedTests
{
 [Fact]public void PreparationKeyIgnoresOutputsAdmissionCredentialsAndBaselineAuthoringNonce()
 {
  var setup=StoneXPreparedFinancialConfigurationTests.Setup();var key=FinancialSeedKey.Compute(setup);
  var config=new Dictionary<string,string?>(setup.ConfigurationTemplates){["Nats:Password"]="different-private-value",
   ["Storage:PostgresConnection"]="Host=127.0.0.1;Database=other_{RunId}"};
  var other=setup with{MutableRoot=Path.Combine(setup.MutableRoot,"other"),RecoveryQualificationSha256=new('e',64),
   FinancialRecipe=setup.FinancialRecipe with{BaselineIdentity=Guid.NewGuid()},ConfigurationTemplates=config,
   SourceLimits=setup.SourceLimits with{MaximumSourceFrames=200}};
  Assert.Equal(key,FinancialSeedKey.Compute(other));
 }
 [Fact]public void PreparationKeyChangesWithCapitalCommissionContractAndRiskConfiguration()
 {
  var setup=StoneXPreparedFinancialConfigurationTests.Setup();var key=FinancialSeedKey.Compute(setup);
  Assert.NotEqual(key,FinancialSeedKey.Compute(setup with{FinancialSettings=setup.FinancialSettings with{InitialCapitalUsd=123456m}}));
  Assert.NotEqual(key,FinancialSeedKey.Compute(setup with{FinancialSettings=setup.FinancialSettings with{CommissionPerContractSideUsd=9m}}));
  Assert.NotEqual(key,FinancialSeedKey.Compute(setup with{Instrument=setup.Instrument with{ContractId="ES20270319"}}));
  Assert.NotEqual(key,FinancialSeedKey.Compute(setup with{FinancialRecipe=setup.FinancialRecipe with{Limits=setup.FinancialRecipe.Limits with{MaximumContracts=14}}}));
 }
 [Theory][InlineData("cash")][InlineData("account")][InlineData("root")][InlineData("revision")][InlineData("package")][InlineData("clean")][InlineData("same-run")]
 public void SealedReceiptCannotAdmitDifferentCashAccountRootPackageOrSeedAsRun(string fault)
 {
  var setup=StoneXPreparedFinancialConfigurationTests.Setup();var id=Guid.NewGuid();
  var receipt=new BacktestingPreparedFinancialSeedReceipt(1,id,FinancialSeedKey.Compute(setup),BacktestingPreparedFinancialAdmission.PackageIdentity(),
   setup.Deployment.Request.SessionId.Date,setup.FinancialSettings.Account,setup.FinancialRecipe.PortfolioId,setup.FinancialRecipe.FundId,
   setup.FinancialRecipe.BookId,Guid.NewGuid(),new(id,1,"strategy-workflow.es-daily-portfolio",new('a',64)),1,10,setup.FinancialSettings.InitialCapitalUsd,true);
  receipt.Require(setup,Guid.NewGuid());
  receipt=fault switch{
   "cash"=>receipt with{InitialCash=1},"account"=>receipt with{AccountAlias="other"},
   "root"=>receipt with{Root=receipt.Root with{SetId=Guid.NewGuid()}},"revision"=>receipt with{FinancialRevision=0},
   "package"=>receipt with{PackageIdentity=new('f',64)},"clean"=>receipt with{Clean=false},_=>receipt};
  Assert.Throws<InvalidDataException>(()=>receipt.Require(setup,fault=="same-run"?id:Guid.NewGuid()));
 }
 [Fact]public void ExplicitPreparedConfigurationNeverChangesActualRunClockAndSourceIdentity()
 {
  var run=Guid.NewGuid();var configuration=Guid.NewGuid();var clock=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(run,1));
  var barrier=new ReplayCausalBarrier(clock.Identity);var work=new ReplayCausalWorkRegistry(clock,barrier);
  using var scheduler=new ReplayBusinessScheduler(clock,barrier,work);
  var legacy=new EsDailyReplayExecutionBinding(clock,scheduler,"model",1,2);
  var seeded=new EsDailyReplayExecutionBinding(clock,scheduler,"model",1,2,configuration);
  Assert.Equal(run,legacy.ConfigurationId);Assert.Equal(run,seeded.RunId);Assert.Equal(configuration,seeded.ConfigurationId);
  Assert.Throws<InvalidOperationException>(()=>new EsDailyReplayExecutionBinding(clock,scheduler,"model",1,2,Guid.Empty));
 }
 [Fact]public void SeededPlanUsesPreparedRootButOnlyItsFreshActualRunCanBindSession()
 {
  var run=Guid.NewGuid();var configuration=Guid.NewGuid();var now=DateTime.SpecifyKind(new DateTime(2026,11,4,14,30,0),DateTimeKind.Utc);
  var clock=new ReplayTimeProvider(new DateTimeOffset(now),new(run,1));var barrier=new ReplayCausalBarrier(clock.Identity);
  using var scheduler=new ReplayBusinessScheduler(clock,barrier,new(clock,barrier));
  var binding=new EsDailyReplayExecutionBinding(clock,scheduler,"model",1,2,configuration);
  var plan=new EsDailyExecutionPlan("model",1,2,configuration,1,new('a',64),1,new(2026,11,4),"ES20261218",[],
   Guid.NewGuid(),Guid.NewGuid(),3,"model"){Automatic=true,ExpectedAssignmentRevision=1};binding.Bind(plan);
  var session=new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailySessionEntityId(run,new(2026,11,4),"ES20261218","UnitOnly");
  Assert.True(binding.CanBindSession(plan,session,now,now,now.AddHours(6)));
  Assert.False(binding.CanBindSession(plan,session with{ScopeId=configuration},now,now,now.AddHours(6)));
  Assert.False(binding.CanBindSession(plan,session with{ScopeId=Guid.NewGuid()},now,now,now.AddHours(6)));
  Assert.False(binding.CanBindSession(plan,session,now.AddHours(6),now,now.AddHours(6)));
  Assert.Equal(run,session.ScopeId);Assert.Equal(configuration,plan.SetId);
 }

 [Theory][InlineData("account")][InlineData("capital")][InlineData("grant")][InlineData("owner")][InlineData("root")][InlineData("version")]
 public void SeedExecutionPublicationCanOnlyAddItsFreshNormalOwnerProfile(string fault)
 {
  var setup=StoneXPreparedFinancialConfigurationTests.Setup();var id=Guid.NewGuid();
  var root=setup.Deployment.Request.Portfolio with{ParameterSetId=id,Version=1,SingleActorExecution=null};
  var reference=new ParameterVersionRef(id,1,"strategy-workflow.es-daily-portfolio",ParameterValueCodec.Hash(ParameterSetValue.From(root)));
  var plan=new EsDailyExecutionPlan(root.AccountAlias,root.PortfolioId,root.FundId,id,1,reference.PayloadSha256,1,new(2026,11,4),"ES20261218",[],
   Guid.NewGuid(),Guid.NewGuid(),setup.FinancialRecipe.BookId,root.AccountAlias);
  var next=root with{Version=2,SingleActorExecution=new(){Enabled=true,GrantId=plan.GrantId,OwnerGeneration=plan.OwnerGeneration}};
  BacktestingPreparedRamNormalGraphCreator.RequireSeedProfileTransition(reference,plan,next);
  next=fault switch{
   "account"=>next with{AccountAlias="other"},"capital"=>next with{MaximumContracts=14},
   "grant"=>next with{SingleActorExecution=next.SingleActorExecution with{GrantId=Guid.NewGuid()}},
   "owner"=>next with{SingleActorExecution=next.SingleActorExecution with{OwnerGeneration=Guid.NewGuid()}},
   "root"=>next with{ParameterSetId=Guid.NewGuid()},_=>next with{Version=3}};
  Assert.Throws<InvalidDataException>(()=>BacktestingPreparedRamNormalGraphCreator.RequireSeedProfileTransition(reference,plan,next));
 }

}
