using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Runtime;

public sealed class WorkflowInputPreparationServiceTests
{
    [Theory]
    [InlineData(TimeFrameType.Daily)]
    [InlineData(TimeFrameType.Weekly)]
    [InlineData(TimeFrameType.Monthly)]
    public async Task Analysis_updates_prepare_real_configuration_while_execution_remains_ES_only(TimeFrameType horizon)
    {
        var options = new IntrinsicTimeStrategyWorkflowOptions { Enabled = true, EsDailyOnly = true, PublishAnalysisUpdates = true };
        var parameters = Substitute.For<IParameterRuntimeSnapshot>();
        parameters.Resolve(Arg.Any<string>(), Arg.Any<TimeFrameType>()).Returns(new ParameterRuntimeResolution(false, false, null));
        var configuration = Substitute.For<IConfigurationDbContext>();
        var expected = new InvalidOperationException("Recorded configuration-provider failure");
        configuration.GetEffectiveRegimeDiscoveryAsync(Arg.Any<DateTime>(), horizon, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery.ResolvedRegimeDiscoveryParameterSet?>(expected));
        var logger = new RecordingLogger(); using var service = Create(options, parameters, configuration, logger);
        await service.PrepareAsync(horizon, default);
        await configuration.Received(1).GetEffectiveRegimeDiscoveryAsync(Arg.Any<DateTime>(), horizon, Arg.Any<CancellationToken>());
        Assert.Same(expected, Assert.Single(logger.Failures));
        Assert.True(options.EsDailyOnly);
    }
    [Fact]
    public async Task Es_only_resident_workload_never_runs_legacy_all_horizon_preparation()
    {
        var options = new IntrinsicTimeStrategyWorkflowOptions { Enabled = true, EsDailyOnly = true };
        var parameters = Substitute.For<IParameterRuntimeSnapshot>(); var configuration = Substitute.For<IConfigurationDbContext>();
        var logger = new RecordingLogger(); using var service = Create(options, parameters, configuration, logger);
        foreach (var horizon in new[] { TimeFrameType.Daily, TimeFrameType.Weekly, TimeFrameType.Monthly })
            await service.PrepareAsync(horizon, default);
        await service.StartAsync(default); await service.StopAsync(default);
        Assert.Empty(parameters.ReceivedCalls()); Assert.Empty(configuration.ReceivedCalls()); Assert.Empty(logger.Failures);
        Assert.True(options.Enabled);
    }

    [Theory]
    [InlineData(TimeFrameType.Daily)]
    [InlineData(TimeFrameType.Weekly)]
    [InlineData(TimeFrameType.Monthly)]
    public async Task Warmup_waits_for_parameters_and_the_horizons_published_assignment_but_reports_real_failures(TimeFrameType horizon)
    {
        var options = new IntrinsicTimeStrategyWorkflowOptions { Enabled = true, RequiresAssignment = true };
        var parameters = Substitute.For<IParameterRuntimeSnapshot>();
        parameters.Enabled.Returns(true);
        parameters.Resolve(Arg.Any<string>(), Arg.Any<TimeFrameType>()).Returns(new ParameterRuntimeResolution(false, false, null));
        var configuration = Substitute.For<IConfigurationDbContext>();
        configuration.GetEffectiveRegimeDiscoveryAsync(Arg.Any<DateTime>(), horizon, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery.ResolvedRegimeDiscoveryParameterSet?>(
                new InvalidOperationException("Actual configuration failure")));
        var logger = new RecordingLogger();
        using var service = Create(options, parameters, configuration, logger);

        await service.PrepareAsync(horizon, default);
        Assert.Empty(configuration.ReceivedCalls());
        Assert.DoesNotContain(parameters.ReceivedCalls(), call => call.GetMethodInfo().Name == "Resolve");
        Assert.Empty(logger.Failures);

        options.ConfigureAssignments([Assignment(horizon)]);
        await service.PrepareAsync(horizon, default);
        Assert.Empty(configuration.ReceivedCalls());
        Assert.Empty(logger.Failures);

        parameters.RunId.Returns(Guid.NewGuid());
        var unassigned = horizon == TimeFrameType.Daily ? TimeFrameType.Weekly : TimeFrameType.Daily;
        await service.PrepareAsync(unassigned, default);
        Assert.Empty(configuration.ReceivedCalls());
        await service.PrepareAsync(horizon, default);
        Assert.Equal("Actual configuration failure", Assert.Single(logger.Failures).Message);
        Assert.NotEmpty(configuration.ReceivedCalls());
    }

    [Fact]
    public async Task Explicitly_disabled_parameter_scope_does_not_fall_back_to_legacy_configuration()
    {
        var parameters = Substitute.For<IParameterRuntimeSnapshot>();
        parameters.Enabled.Returns(true);
        parameters.RunId.Returns(Guid.NewGuid());
        parameters.Resolve(Arg.Any<string>(), Arg.Any<TimeFrameType>()).Returns(new ParameterRuntimeResolution(true, true, null));
        var configuration = Substitute.For<IConfigurationDbContext>();
        var logger = new RecordingLogger();
        using var service = Create(new() { Enabled = true }, parameters, configuration, logger);
        await service.PrepareAsync(TimeFrameType.Daily, default);
        Assert.Empty(configuration.ReceivedCalls());
        Assert.Empty(logger.Failures);
    }

    static IntrinsicTimeFundAssignment Assignment(TimeFrameType horizon) =>
        new(101, 701, "Development", "Future", "ES", horizon, default!, 1, DateTime.UnixEpoch, null);

    static WorkflowInputPreparationService Create(IntrinsicTimeStrategyWorkflowOptions options,
        IParameterRuntimeSnapshot parameters, IConfigurationDbContext configuration, RecordingLogger logger) =>
        new(options, configuration, Substitute.For<IStrategyDeploymentReader>(), new WorkflowSelectionConfigurationCache(),
            new WorkflowPreparedConfigurationCache(), new MarketConditionEventRiskAdapter(Substitute.For<IDbContextFactory>(),
                Substitute.For<TomasAI.IFM.Domain.MarketData.Shared.ServiceApi.IDownloadLogQueryApi>()),
            new WorkflowCompositionInputCache(Substitute.For<IMarketDataApi>(), Substitute.For<ICompositionRoutePlanStore>(),
                new DatasetWorkerAdmissionRegistry()), logger, parameters);

    sealed class RecordingLogger : ILogger<WorkflowInputPreparationService>
    {
        public List<Exception> Failures { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter)
        { if (level >= LogLevel.Warning && error is not null) Failures.Add(error); }
    }
}
