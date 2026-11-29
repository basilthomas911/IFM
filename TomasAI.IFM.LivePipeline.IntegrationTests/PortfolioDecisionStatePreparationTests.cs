using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Model;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using Xunit;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class PortfolioDecisionStatePreparationTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Financial_warmup_uses_only_assigned_authorities_when_assignment_is_required(bool required, bool assigned)
    {
        var options = new IntrinsicTimeStrategyWorkflowOptions { RequiresAssignment = required, PortfolioId = 1 };
        if (assigned) options.ConfigureAssignments([Assignment(TimeFrameType.Daily), Assignment(TimeFrameType.Weekly)]);
        int[] expected = assigned ? required ? [101] : [101, 1] : required ? [] : [1];
        Assert.Equal(expected, PortfolioDecisionStatePreparationService.PortfolioIds(options));
    }

    [Fact]
    public async Task Hosted_worker_waits_for_provisioning_without_reading_fallback_authority_and_keeps_genuine_failures_visible()
    {
        var transactions = Substitute.For<IPostgresEventTransaction>();
        transactions.ExecuteOnceAsync(Arg.Any<Func<EnlistedEventTransaction, CancellationToken, Task<PortfolioDecisionFinancialState>>>(),
            Arg.Any<CancellationToken>()).Returns(_ => Task.FromException<PortfolioDecisionFinancialState>(new InvalidOperationException("Actual authority failure")));
        var options = new IntrinsicTimeStrategyWorkflowOptions { Enabled = true, RequiresAssignment = true, PortfolioId = 1 };
        var logger = new RecordingLogger();
        using var service = new PortfolioDecisionStatePreparationService(new PortfolioOrderCompositionStore(transactions),
            new PortfolioDecisionStateCache(), options, logger);
        await service.StartAsync(default);
        try
        {
            await Task.Delay(1100);
            Assert.Empty(transactions.ReceivedCalls());
            Assert.False(logger.Warning.Task.IsCompleted);
            options.ConfigureAssignments([Assignment(TimeFrameType.Daily)]);
            Assert.Equal("Actual authority failure", (await logger.Warning.Task.WaitAsync(TimeSpan.FromSeconds(4))).Message);
            Assert.NotEmpty(transactions.ReceivedCalls());
        }
        finally { await service.StopAsync(default); }
    }

    static IntrinsicTimeFundAssignment Assignment(TimeFrameType frame) =>
        new(101, (int)frame + 700, "Development", "Future", "ES", frame, default!, 1, DateTime.UnixEpoch, null);
    sealed class RecordingLogger : ILogger<PortfolioDecisionStatePreparationService>
    {
        public TaskCompletionSource<Exception> Warning { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter)
        { if (level >= LogLevel.Warning && error is not null) Warning.TrySetResult(error); }
    }
}
