using Xunit;
using System.Net;
using TomasAI.IFM.Application.Api.Server.Core.Http.Endpoints;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
namespace TomasAI.IFM.LivePipeline.IntegrationTests;
public class EsDailyRolloverGuardTests
{
 static EsDailyExecutionPlan Plan()=>new("paper",101,701,Guid.NewGuid(),1,"hash",1,new DateOnly(2026,12,18),"ES20261218",[],Guid.NewGuid(),Guid.NewGuid(),1,"financial");
 static RetireStagedEsDailyGrantRequest Request(EsDailyExecutionPlan p)=>new(p.GrantId,p.OwnerGeneration,p.Account,330,4,0,Guid.NewGuid(),p.OwnerGeneration,Guid.NewGuid(),Guid.NewGuid(),new DateTime(2026,12,18,16,0,0,DateTimeKind.Utc),new DateTime(2026,12,18,16,2,0,DateTimeKind.Utc));
 [Theory][InlineData(true,"127.0.0.1",true)][InlineData(true,"::1",true)][InlineData(false,"127.0.0.1",false)][InlineData(true,"203.0.113.1",false)][InlineData(true,null,false)]
 public void Loopback_and_environment_both_required(bool dev,string? address,bool expected)=>Assert.Equal(expected,EsDailyRolloverEndpoints.Allowed(dev,address is null?null:IPAddress.Parse(address)));
 [Fact]public void Immutable_retry_has_same_canonical_hash_and_source_owner_operation(){var p=Plan();var r=Request(p);var a=EsDailyRolloverEndpoints.Command(p,r);var b=EsDailyRolloverEndpoints.Command(p,r);Assert.Equal(a.InputSha256,b.InputSha256);Assert.Equal(p.OwnerGeneration,a.OperationId);Assert.Equal(p.GrantId,a.Body.GrantId);Assert.NotEqual(a.InputSha256,EsDailyRolloverEndpoints.Command(p,r with{ExpectedFinancialRevision=331}).InputSha256);}
 [Fact]public void Changed_grant_account_owner_or_epoch_rejected(){var p=Plan();var r=Request(p);foreach(var changed in new[]{r with{GrantId=Guid.NewGuid()},r with{OwnerGeneration=Guid.NewGuid()},r with{Account="foreign"},r with{OperationId=Guid.NewGuid()},r with{ExpectedBrokerOwnerEpoch=0},r with{RequestedAtUtc=DateTime.SpecifyKind(r.RequestedAtUtc,DateTimeKind.Unspecified)}})Assert.Throws<InvalidOperationException>(()=>EsDailyRolloverEndpoints.Command(p,changed));}
 [Theory][InlineData("Production","127.0.0.1")][InlineData("Development","203.0.113.1")]
 public async Task Real_handlers_reject_before_plan_file_or_financial_dependencies(string environment,string address)
 {
  var env=NSubstitute.Substitute.For<Microsoft.Extensions.Hosting.IHostEnvironment>();env.EnvironmentName=environment;
  var services=new Microsoft.Extensions.DependencyInjection.ServiceCollection();Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services,env);
  using var provider=Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
  var context=new Microsoft.AspNetCore.Http.DefaultHttpContext{RequestServices=provider};context.Connection.RemoteIpAddress=IPAddress.Parse(address);
  foreach(var method in new[]{"StatusAsync","RetireAsync"})
  {
   var target=typeof(EsDailyRolloverEndpoints).GetMethod(method,System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
   var arguments=method=="StatusAsync"?new object[]{context,CancellationToken.None}:new object[]{context,Request(Plan()),CancellationToken.None};
   var result=await (Task<Microsoft.AspNetCore.Http.IResult>)target.Invoke(null,arguments)!;
   Assert.Equal(404,Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(result).StatusCode);
  }
 }}
