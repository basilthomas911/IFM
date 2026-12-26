using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class SnapshotSessionBindingTests
{
 static readonly DateTime Open=new(2026,11,4,14,30,0,DateTimeKind.Utc);
 static readonly DateTime Flatten=Open.AddHours(6.25);
 static (EsDailyExecutionPlan Plan,EsDailySessionEntityId Session) Data()
 {var id=new EsDailySessionEntityId(Guid.NewGuid(),new(2026,11,4),"ES20261218","ControlledBindingOnly_NoFinancialSession");return(new("Owned.Emulator",101,701,id.ScopeId,1,new('a',64),1,id.Date,id.Contract,[],Guid.NewGuid(),Guid.NewGuid(),1,"Owned.FinancialReference"){Automatic=true,ExpectedAssignmentRevision=1},id);}
 [Fact]public void SnapshotSessionInfrastructureDoesNotRequireAnAcceptedLegacyCandidate()
 {var(p,id)=Data();Assert.True(p.CanBindSession(id,Open,Open,Flatten));Assert.False(p.CanActivate(id,Open,Open,Flatten,false,false));Assert.True(p.CanActivate(id,Open,Open,Flatten,true,false));}
 [Fact]public void ExistingPinnedLegacyAssignmentStillPreventsLegacyActivation()
 {var(p,id)=Data();Assert.False(p.CanActivate(id,Open,Open,Flatten,true,true));}
 [Theory][InlineData("foreign-run")][InlineData("foreign-contract")][InlineData("no-assignment")][InlineData("not-automatic")][InlineData("after-expiry")][InlineData("past-flatten")][InlineData("non-utc")]
 public void SnapshotSessionBindingRetainsFinancialIdentityAndLifetimeGuards(string field)
 {var(p,id)=Data();var now=Open;if(field=="foreign-run")id=id with{ScopeId=Guid.NewGuid()};if(field=="foreign-contract")id=id with{Contract="ES20270319"};if(field=="no-assignment")p=p with{ExpectedAssignmentRevision=0};if(field=="not-automatic")p=p with{Automatic=false};if(field=="after-expiry")id=id with{Date=new(2027,1,4)};if(field=="past-flatten")now=Flatten;if(field=="non-utc")now=DateTime.SpecifyKind(Open,DateTimeKind.Unspecified);Assert.False(p.CanBindSession(id,now,Open,Flatten));}
}
