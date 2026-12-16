using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Command.State;
using TomasAI.IFM.Domain.Portfolio.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.Identities;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayPortfolioFinancialPreparationVersionTests
{
    sealed class ReachedLedgerBoundary : Exception;

    [Theory][InlineData(false)][InlineData(true)]
    public async Task Preparation_binds_committed_policy_version_and_retries_without_changing_limits_or_duplicating_delegations(bool four)
    {
        var input = ReplayPortfolioFinancialBaselineTests.Input(four); var b = input.Baseline;
        var at = b.Portfolio.EffectiveFromUtc;
        var aggregate = new PortfolioAggregate();
        aggregate.Create(Guid.NewGuid(), b.Portfolio, at, "test");
        aggregate.AssignFinancialPolicy(Guid.NewGuid(), aggregate.Revision,
            b.Policy with { OperatingState = PortfolioFinancialPolicyState.Active }, at, "test");
        aggregate.AddFund(Guid.NewGuid(), aggregate.Revision, new(b.Portfolio.PortfolioId,b.Fund.FundId), at,"test");
        Assert.Equal(2,aggregate.Current!.PortfolioVersion);
        // Demonstrate the original failure through the real aggregate.
        Assert.Throws<ArgumentException>(() => aggregate.DelegateAllocation(Guid.NewGuid(),aggregate.Revision,b.Allocation,at,"test"));
        var fund = new PortfolioFundAggregate(); fund.Create(Guid.NewGuid(),b.Fund,at,"test");
        var portfolios=Substitute.For<IPortfolioCommandApi>();var funds=Substitute.For<IPortfolioFundCommandApi>();
        var policies=Substitute.For<IPortfolioFinancialPolicyCommandApi>();var sources=Substitute.For<IPortfolioEventStore>();
        sources.LoadPortfolioAsync(Arg.Any<PortfolioId>(),Arg.Any<CancellationToken>()).Returns(_=>Task.FromResult(aggregate));
        sources.LoadFundAsync(Arg.Any<PortfolioFundId>(),Arg.Any<CancellationToken>()).Returns(_=>Task.FromResult(fund));
        var policy=new PortfolioFinancialPolicyAggregate();policy.Create(Guid.NewGuid(),Guid.NewGuid(),b.Policy,at,"test");
        sources.LoadPolicyAsync(Arg.Any<PortfolioFinancialPolicyId>(),Arg.Any<CancellationToken>()).Returns(Task.FromResult(policy));
        portfolios.CreatePortfolioAsync(Arg.Any<PortfolioReadModel>(),Arg.Any<Guid>(),Arg.Any<CancellationToken>()).Returns(new ServiceResult<Guid>(Guid.NewGuid()));
        policies.CreatePolicyAsync(Arg.Any<PortfolioFinancialPolicyReadModel>(),Arg.Any<Guid>(),Arg.Any<CancellationToken>()).Returns(new ServiceResult<Guid>(Guid.NewGuid()));
        funds.CreateFundMandateAsync(Arg.Any<FundMandateReadModel>(),Arg.Any<Guid>(),Arg.Any<CancellationToken>()).Returns(new ServiceResult<Guid>(Guid.NewGuid()));
        funds.AssignTradeTemplateAsync(Arg.Any<FundTradeTemplateAssignmentReadModel>(),Arg.Any<long>(),Arg.Any<CancellationToken>()).Returns(call=>{
            var assignment=call.Arg<FundTradeTemplateAssignmentReadModel>();Assert.Equal(2,assignment.PortfolioVersion);
            fund.AssignTradeTemplate(Guid.NewGuid(),call.Arg<long>(),assignment,at,"test");return new ServiceResult<Guid>(Guid.NewGuid());});
        portfolios.DelegateAllocationAsync(Arg.Any<FundAllocationReadModel>(),Arg.Any<long>(),Arg.Any<CancellationToken>()).Returns(call=>{
            var allocation=call.Arg<FundAllocationReadModel>();Assert.Equal(b.Allocation with{PortfolioVersion=2},allocation);
            aggregate.DelegateAllocation(Guid.NewGuid(),call.Arg<long>(),allocation,at,"test");return new ServiceResult<Guid>(Guid.NewGuid());});
        portfolios.DelegateRiskEnvelopeAsync(Arg.Any<FundRiskEnvelopeReadModel>(),Arg.Any<long>(),Arg.Any<CancellationToken>()).Returns(call=>{
            var envelope=call.Arg<FundRiskEnvelopeReadModel>();Assert.Equal(b.Envelope with{PortfolioVersion=2},envelope);
            aggregate.DelegateRiskEnvelope(Guid.NewGuid(),call.Arg<long>(),envelope,at,"test");return new ServiceResult<Guid>(Guid.NewGuid());});
        portfolios.ChangePortfolioStateAsync(Arg.Any<PortfolioId>(),Arg.Any<long>(),Arg.Any<PortfolioOperatingState>(),Arg.Any<string>(),Arg.Any<CancellationToken>())
            .Returns(_=>Task.FromException<ServiceResult<Guid>>(new ReachedLedgerBoundary()));
        var clock=new ReplayTimeProvider(new DateTimeOffset(at),new(Guid.NewGuid(),1));var barrier=new ReplayCausalBarrier(clock.Identity);
        var registry=new ReplayCausalWorkRegistry(clock,barrier);var root=barrier.BeginFrame(clock.Identity,1);
        using(registry.EnterRoot(root))
        {
            var service=new ReplayPortfolioFinancialPreparation(clock,barrier,()=>true,portfolios,funds,policies,
                Substitute.For<IPortfolioFinancialApi>(),sources,Substitute.For<IPortfolioDbReadContext>(),
                new(clock,barrier,ReplayPortfolioFinancialPreparation.CreateGrant(input)));
            await Assert.ThrowsAsync<ReachedLedgerBoundary>(()=>service.PrepareAsync(input,default));
            await Assert.ThrowsAsync<ReachedLedgerBoundary>(()=>service.PrepareAsync(input,default));
        }
        root.CompleteAfterDurableEffectsRegistered();
        await funds.Received(b.Assignments.Length).AssignTradeTemplateAsync(Arg.Any<FundTradeTemplateAssignmentReadModel>(),Arg.Any<long>(),Arg.Any<CancellationToken>());
        await portfolios.Received(1).DelegateAllocationAsync(Arg.Any<FundAllocationReadModel>(),Arg.Any<long>(),Arg.Any<CancellationToken>());
        await portfolios.Received(1).DelegateRiskEnvelopeAsync(Arg.Any<FundRiskEnvelopeReadModel>(),Arg.Any<long>(),Arg.Any<CancellationToken>());
        Assert.Equal(1,b.Allocation.PortfolioVersion);Assert.Equal(input.BaselineSha256,TomasAI.IFM.Domain.Portfolio.Shared.Financial.FinancialCanonicalHash.Compute(b));
    }
}
