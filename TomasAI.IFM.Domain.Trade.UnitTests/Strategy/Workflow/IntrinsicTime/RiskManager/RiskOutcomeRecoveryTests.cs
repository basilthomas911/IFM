using FluentAssertions;
using NSubstitute;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Domain.Portfolio.Persistence;
using TomasAI.IFM.Domain.Portfolio.Command.State;
using TomasAI.IFM.Domain.Portfolio.Shared.Events;
using TomasAI.IFM.Domain.Portfolio.Shared.Fund.Events;
using TomasAI.IFM.Domain.Portfolio.Shared.FinancialPolicy.Events;
using TomasAI.IFM.Domain.Portfolio.Shared.Commands;
using TomasAI.IFM.Domain.Portfolio.Shared.Identities;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Realtime;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.RiskManager;

public sealed class RiskOutcomeRecoveryTests
{
    [Fact]
    public async Task Single_actor_submission_outcome_is_not_a_legacy_Fund_order_terminal_risk()
    {
        var input=await RiskFixture.Command();
        var source=new WorkflowStrategyStateUpdatedEvent { State=new() {
            CurrentStage=StrategyWorkflowStage.RiskManagement,Status=WorkflowStrategyMachineStatus.Completed,
            Outcome=StrategyWorkflowOutcome.NoTrade,TerminalAtUtc=input.ExpiresAtUtc,
            OrderComposition=new() { Result=input.CompositionResult },ExecutionGrantId=Guid.NewGuid()
        } };
        source.TerminalRisk.Should().BeNull();
        var funds=Substitute.For<TomasAI.IFM.Application.Contracts.Portfolio.IPortfolioFundOrderReader>();
        using var service=new RiskObservationRecoveryService(null!,null!,funds,Substitute.For<IActorService>(),
            NullLogger<RiskObservationRecoveryService>.Instance,null!);
        await service.SynchronizeAsync(source,default);
        await funds.DidNotReceiveWithAnyArgs().ReadOrderAsync(default,default,default);
        (source with { State=source.State with { ExecutionGrantId=Guid.Empty } }).TerminalRisk.Should().NotBeNull();
    }

    [Theory]
    [InlineData(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement.PortfolioRiskDecisionStatus.ExecuteTradeOrders)]
    [InlineData(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement.PortfolioRiskDecisionStatus.NoTradeOrders)]
    public async Task Portfolio_decisions_do_not_emit_legacy_fund_terminal_outcomes(
        TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement.PortfolioRiskDecisionStatus status)
    {
        var input = await RiskFixture.Command();
        var source = new WorkflowStrategyStateUpdatedEvent { State = new()
        {
            CurrentStage = StrategyWorkflowStage.RiskManagement, Status = WorkflowStrategyMachineStatus.Completed,
            TerminalAtUtc = input.ExpiresAtUtc, OrderComposition = new() { Result = input.CompositionResult },
            PortfolioRiskDecision = new() { Status = status }
        } };
        source.TerminalRisk.Should().BeNull();
        var funds = Substitute.For<TomasAI.IFM.Application.Contracts.Portfolio.IPortfolioFundOrderReader>();
        var service = new RiskObservationRecoveryService(null!, null!, funds, Substitute.For<IActorService>(),
            NullLogger<RiskObservationRecoveryService>.Instance, null!);
        await service.SynchronizeAsync(source, CancellationToken.None);
        await funds.DidNotReceiveWithAnyArgs().ReadOrderAsync(default, default, default);
    }
    [Fact]
    public void Projection_cursor_never_resets_or_moves_backwards()
    {
        RiskObservationRecoveryService.Advance(100, []).Should().Be(100);
        RiskObservationRecoveryService.Advance(100, [90, 95]).Should().Be(100);
        RiskObservationRecoveryService.Advance(100, [101, 102]).Should().Be(102);
    }
    [Fact]
    public async Task Lost_fund_reply_recovers_from_committed_state_without_resending_or_renewing_expiry()
    {
        var input = await RiskFixture.Command();
        var source = new WorkflowStrategyStateUpdatedEvent { Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), WorkflowId = input.WorkflowId, State = new() { WorkflowId = input.WorkflowId, CurrentStage = StrategyWorkflowStage.RiskManagement, Status = WorkflowStrategyMachineStatus.TimedOut, TerminalAtUtc = input.ExpiresAtUtc, OrderComposition = new() { Result = input.CompositionResult } } };
        var evidence = source.TerminalRisk!;
        var order = new FundOrderProjectionReadModel { OrderId = evidence.OrderId, PortfolioId = evidence.PortfolioId, FundId = evidence.FundId, IdempotencyKey = Guid.NewGuid(), Status = "RiskPending", AggregateVersion = 3, WorkflowId = evidence.WorkflowId, CompositionResultHash = evidence.CompositionHash };
        var aggregate = new PortfolioFundAggregate();
        aggregate.Replay([new FundCompositionReservedEvent(Guid.NewGuid(), Guid.NewGuid(), 1, DateTime.UtcNow, "fixture", new() { Order = order, Trades = [new() { OrderId = order.OrderId }] })]);
        var funds = Substitute.For<TomasAI.IFM.Application.Contracts.Portfolio.IPortfolioFundOrderReader>();
        funds.ReadOrderAsync(Arg.Any<PortfolioFundId>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(aggregate.Composition(call.ArgAt<int>(1)).Order));
        var actors = Substitute.For<IActorService>(); var calls = 0;
        actors.RequestAsync<SynchronizeFundRiskOutcomeCommand, PortfolioFundId>(Arg.Any<SynchronizeFundRiskOutcomeCommand>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            calls++; var command = call.Arg<SynchronizeFundRiskOutcomeCommand>();
            command.Evidence.Should().Be(evidence); command.RequestedOnUtc.Should().Be(input.ExpiresAtUtc);
            aggregate.Replay([new FundCompositionStateChangedEvent(Guid.NewGuid(), command.CommandId, 2, DateTime.UtcNow, "fixture", order with { AggregateVersion = 4, Status = "Expired", TerminalRisk = evidence })]);
            return ValueTask.FromException<ServiceResult<Guid>>(new TimeoutException("Reply lost after durable commit"));
        });
        var service = new RiskObservationRecoveryService(null!, null!, funds, actors, NullLogger<RiskObservationRecoveryService>.Instance, null!);
        await FluentActions.Awaiting(() => service.SynchronizeAsync(source, CancellationToken.None)).Should().ThrowAsync<TimeoutException>();
        var restarted = new RiskObservationRecoveryService(null!, null!, funds, actors, NullLogger<RiskObservationRecoveryService>.Instance, null!);
        await restarted.SynchronizeAsync(source, CancellationToken.None); calls.Should().Be(1);
        aggregate.Composition(order.OrderId).Order.TerminalRisk!.DecidedAtUtc.Should().Be(input.ExpiresAtUtc);
    }
}
