using System.Text.Json;
using Ifm.SnapshotFinancialCaseSetup;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialOwnedInvocation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
public sealed class CaseSetupAuthorityTests
{
 static FinancialCaseSetupBlueprint Blueprint()=>JsonSerializer.Deserialize<FinancialCaseSetupBlueprint>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"blueprint.json")),WorkerV2Files.Json)!;
 static FinancialOwnedSubject Subject(FinancialFrameLeaseTests.Fixture f,FinancialCaseSetupBlueprint b)=>new(f.Run,7,f.Generation,Guid.NewGuid(),"Controlled.NotAnActualSource",b.Recipe.PortfolioId.ToString(),b.Recipe.FundId.ToString(),b.Recipe.AccountAlias,"ES20261218");
 [Fact]public async Task Late_bound_authority_initially_denies_and_cannot_materialize_without_real_frame_or_catalogs()
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();var b=Blueprint();var authority=new FinancialRootCaseOpeningAuthority(f.Clock,f.Owner,Subject(f,b),b,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());
  Assert.Equal(Guid.Empty,authority.OpeningOperationId);Assert.False(authority.Allows(null!,null!,null!));Assert.False(authority.AllowsQualification(null!,null!,null!));
  Assert.Throws<InvalidOperationException>(()=>authority.Materialize([]));
  var frame=f.Work.BeginFrame(1);using(f.Work.EnterRoot(frame)){Assert.Throws<InvalidDataException>(()=>authority.Materialize([]));await f.Work.CompleteCurrentFrameAsync(default);}
 }
 [Fact]public async Task Cross_container_registration_is_same_initially_denied_instance_and_preserves_false_development_policy()
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();var b=Blueprint();var dir=Path.Combine(Path.GetTempPath(),"ifm-case-setup-component-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
  try{var path=Path.Combine(dir,"blueprint.json");WorkerV2Files.WriteImmutable(path,b);var bytes=File.ReadAllBytes(path);var pin=new WorkerPinnedFile(path,bytes.Length,WorkerV2Files.Hash(bytes));var services=new ServiceCollection();var policy=new FinancialDevelopmentPolicy(false);services.AddSingleton(policy);await using var injector=new Container();var env=Substitute.For<IHostEnvironment>();env.EnvironmentName.Returns("Backtesting");
   // This is registration-only controlled data; no admitted worker/financial invocation is constructed or executed.
   var invocation=new FinancialOwnedInvocationEnvelope(1,"Controlled.NotInvoked",false,null!,Subject(f,b),null!,null!,null!,null!,null!,null!);
   FinancialRootCaseSetupRegistration.Install(services,injector,env,invocation,f.Owner,f.Clock,pin,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());
   using var provider=services.BuildServiceProvider();var actual=provider.GetRequiredService<IBacktestingOpeningCapitalAuthority>();Assert.Same(actual,injector.GetInstance<IBacktestingOpeningCapitalAuthority>());Assert.False(actual.Allows(null!,null!,null!));Assert.Same(policy,provider.GetRequiredService<FinancialDevelopmentPolicy>());Assert.Throws<InvalidOperationException>(()=>{FinancialRootCaseSetupRegistration.Install(services,injector,env,invocation,f.Owner,f.Clock,pin,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());});
  }finally{Directory.Delete(dir,true);}
 }
 [Fact]public async Task Foreign_subject_underfunding_or_reused_operation_identity_reject_before_binding()
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();var b=Blueprint();var s=Subject(f,b);var id=Guid.NewGuid();
  Assert.Throws<InvalidDataException>(()=>new FinancialRootCaseOpeningAuthority(f.Clock,f.Owner,s with{RunId=Guid.NewGuid()},b,id,Guid.NewGuid(),Guid.NewGuid()));
  Assert.Throws<InvalidDataException>(()=>new FinancialRootCaseOpeningAuthority(f.Clock,f.Owner,s,b with{InitialCapitalUsd=50000},id,Guid.NewGuid(),Guid.NewGuid()));
  Assert.Throws<InvalidDataException>(()=>new FinancialRootCaseOpeningAuthority(f.Clock,f.Owner,s,b,id,id,Guid.NewGuid()));
 }
 [Fact]public async Task Foreign_input_subject_rejects_before_catalog_or_baseline_materialization()
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();var b=Blueprint();var authority=new FinancialRootCaseOpeningAuthority(f.Clock,f.Owner,Subject(f,b),b,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());var frame=f.Work.BeginFrame(1);using(f.Work.EnterRoot(frame)){
   var input=new FinancialCaseSetupInput(1,new('a',64),new('b',64),null!,b.ValueDate,100000,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()){Subject=authority.Subject with{RunId=Guid.NewGuid()}};
   var error=Assert.Throws<InvalidDataException>(()=>authority.BindOnce(input));Assert.Equal("FINANCIAL.SETUP.ORIGINAL_SUBJECT_CHANGED",error.Message);Assert.Equal(Guid.Empty,authority.OpeningOperationId);await f.Work.CompleteCurrentFrameAsync(default);
  }
 }
}
