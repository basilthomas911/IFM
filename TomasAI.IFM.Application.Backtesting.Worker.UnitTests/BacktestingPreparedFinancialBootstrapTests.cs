using Microsoft.Extensions.DependencyInjection;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class BacktestingPreparedFinancialBootstrapTests
{
    [Fact]public void Registration_binds_the_same_explicit_capability_without_starting_services_or_preparing_money()
    {
        var input=ReplayPortfolioFinancialBaselineTests.Input(four:true);
        var clock=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var services=new ServiceCollection();using var container=new Container();
        BacktestingPreparedFinancialBootstrap.Install(services,container,clock,barrier,input);
        var authority=Assert.IsType<ReplayOpeningCapitalAuthority>(services.Single(s=>s.ServiceType==typeof(ReplayOpeningCapitalAuthority)).ImplementationInstance);
        Assert.Same(authority,services.Single(s=>s.ServiceType==typeof(IBacktestingOpeningCapitalAuthority)).ImplementationInstance);
        Assert.Same(authority,container.GetInstance<IBacktestingOpeningCapitalAuthority>());
        Assert.DoesNotContain(services,s=>s.ServiceType==typeof(Microsoft.Extensions.Hosting.IHostedService));
        Assert.Throws<InvalidOperationException>(()=>BacktestingPreparedFinancialBootstrap.Install(services,container,clock,barrier,input));
    }

    [Fact]public void Preparation_without_an_actual_business_frame_fails_before_resolving_any_owner()
    {
        var clock=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);using var services=new ServiceCollection().BuildServiceProvider();
        var helper=new BacktestingPreparedFinancialBootstrap(services,clock,barrier);
        var error=Assert.Throws<InvalidOperationException>(()=>{_=helper.PrepareAsync(null!,null!,null!,null!,null!,"not-a-financial-run",default);});
        Assert.Equal("BACKTEST.PREPARED_FINANCIAL.ACTUAL_BUSINESS_FRAME_REQUIRED",error.Message);
    }

    [Theory][InlineData("grant")][InlineData("generation")][InlineData("date")][InlineData("account")]
    [InlineData("portfolio")][InlineData("fund")][InlineData("sourceHash")][InlineData("namespace")]
    public void Explicit_recipe_and_current_command_cannot_be_replaced_by_defaults(string fault)
    {
        var input=ReplayPortfolioFinancialBaselineTests.Input(four:true);var run=Guid.NewGuid();
        var prepared=new BacktestingPreparedResidentContext(Guid.NewGuid(),Guid.NewGuid(),1,input.ValueDate,new('e',64),null!,128);
        var intent=new BacktestingResidentExecutionIntent(Guid.NewGuid(),Guid.NewGuid(),input.ValueDate,"ES20261218");
        var request=new EsDailyDeploymentRequest{SessionId=new(run,input.ValueDate,intent.Contract),Portfolio=new(){ParameterSetId=run,
            AccountAlias=input.Baseline.Ledger.Book!.ExecutionAccountReference,PortfolioId=input.Baseline.Portfolio.PortfolioId,FundId=input.Baseline.Fund.FundId},
            PreparedConfiguration=new(run,1,Guid.NewGuid(),new('a',64),input.FrozenInputSha256,prepared.PayloadSha256,new())};
        var command=new BeginEsDailyDeploymentCommand{CommandId=Guid.NewGuid(),EntityId=new(Guid.NewGuid()),Request=request};
        const string ns="UnitOnly.ExplicitRecipe";
        BacktestingPreparedFinancialBootstrap.ValidateInput(prepared,input,command,intent,ns);
        var altered=intent;var changed=request;var changedNamespace=ns;
        if(fault=="grant")altered=altered with{GrantId=Guid.Empty};
        if(fault=="generation")altered=altered with{OwnerGeneration=Guid.Empty};
        if(fault=="date")altered=altered with{FirstSession=input.ValueDate.AddDays(1)};
        if(fault=="account")changed=changed with{Portfolio=changed.Portfolio with{AccountAlias="foreign"}};
        if(fault=="portfolio")changed=changed with{Portfolio=changed.Portfolio with{PortfolioId=999}};
        if(fault=="fund")changed=changed with{Portfolio=changed.Portfolio with{FundId=999}};
        if(fault=="sourceHash")changed=changed with{PreparedConfiguration=changed.PreparedConfiguration! with{CaseSha256=new('f',64)}};
        if(fault=="namespace")changedNamespace="";
        Assert.Throws<InvalidDataException>(()=>BacktestingPreparedFinancialBootstrap.ValidateInput(prepared,input,command with{Request=changed},altered,changedNamespace));
    }
}
