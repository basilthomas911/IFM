using System.Reflection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;
public class ReadbackBroker:DispatchProxy
{
 public BrokerSubmissionOwnership Ownership=new("Owned",9,2,100,false,DateTime.UtcNow);public BrokerAccountSnapshot Account=new("Owned","USD",1000,1000,true,true,2,DateTime.UtcNow,[]);public readonly List<string> Calls=[];
 protected override object? Invoke(MethodInfo? method,object?[]? args){Calls.Add(method!.Name);return method.Name switch{"ReadSubmissionOwnershipAsync"=>ValueTask.FromResult(Ownership),"GetAccountSnapshotAsync"=>ValueTask.FromResult(Account),"ReadSubmissionCoverageAsync"=>throw new InvalidOperationException("EM.RECOVERY.CURRENT_OWNER_REQUIRED"),_=>throw new InvalidOperationException("Unexpected broker call:"+method.Name)};}
}
public sealed class ReadbackTests
{
 [Fact]public async Task Released_owner_readback_uses_actual_account_without_current_owner_coverage(){var port=DispatchProxy.Create<ITradeBroker,ReadbackBroker>();var b=(ReadbackBroker)(object)port;var result=await EsDailyPartialStartupRetirementReadback.ReadAsync(port,"Owned",1000,CancellationToken.None);Assert.Same(b.Ownership,result.Ownership);Assert.Same(b.Account,result.Account);Assert.Equal(new[]{"ReadSubmissionOwnershipAsync","GetAccountSnapshotAsync"},b.Calls);}
 [Theory][InlineData("active")][InlineData("account")][InlineData("position")][InlineData("cash")][InlineData("incomplete")][InlineData("generation")]
 public async Task Nonreleased_or_uncertain_actual_account_is_retained(string mutation){var port=DispatchProxy.Create<ITradeBroker,ReadbackBroker>();var b=(ReadbackBroker)(object)port;switch(mutation){case "active":b.Ownership=b.Ownership with{ExclusiveOwnerActive=true};break;case "account":b.Account=b.Account with{AccountAlias="Other"};break;case "position":b.Account=b.Account with{Positions=[new("ES",1,100)]};break;case "cash":b.Account=b.Account with{CashBalance=999};break;case "incomplete":b.Account=b.Account with{Complete=false};break;case "generation":b.Account=b.Account with{Generation=3};break;}await Assert.ThrowsAsync<InvalidOperationException>(()=>EsDailyPartialStartupRetirementReadback.ReadAsync(port,"Owned",1000,CancellationToken.None));Assert.DoesNotContain("ReadSubmissionCoverageAsync",b.Calls);}
 [Fact]public void Result_reports_real_retirement_and_account_without_fabricated_final_coverage(){var t=typeof(EsDailyPartialStartupRetirement);Assert.NotNull(t.GetProperty("ActualRetirement"));Assert.NotNull(t.GetProperty("AfterAccount"));Assert.Null(t.GetProperty("AfterCoverage"));}
}
