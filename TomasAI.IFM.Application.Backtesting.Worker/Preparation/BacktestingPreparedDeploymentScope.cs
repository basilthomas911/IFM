using MessagePack;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.ServiceApi;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

[MessagePackObject]
public sealed record BacktestingPreparedDeploymentInput([property: Key(0)] EsDailyDeploymentRequest Request,
    [property: Key(1)] EsDailyMorningGuardParameterSet Guard, [property: Key(2)] EsDailyStopRiskPolicy StopRiskPolicy);

/// <summary>Application-owned prepared publication capability. A command cannot grant itself this
/// capability. The creator binds the held immutable configuration to its actual run/resource owner.
/// Body hashing is cold deployment setup, never snapshot capture or strategy calculation.</summary>
public sealed class BacktestingPreparedDeploymentScope : IEsDailyPreparedDeploymentScope
{
    readonly ReplayTimeProvider clock;
    readonly EsDailyPreparedDeploymentConfiguration expected;
    readonly BacktestingPreparedDeploymentInput input;
    readonly Action requireHeldScope;
    readonly string bodyHash;

    public BacktestingPreparedDeploymentScope(BacktestingResidentRunContext run, ReplayTimeProvider clock,
        EsDailyPreparedDeploymentConfiguration expected, BacktestingPreparedDeploymentInput input, Action requireHeldScope)
    {
        ArgumentNullException.ThrowIfNull(run); ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(expected); ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(requireHeldScope);
        if (run.RunId == Guid.Empty || run.Generation <= 0 || expected.RunId != run.RunId ||
            clock.Identity.RunId != run.RunId || clock.Identity.Generation != run.Generation ||
            expected.ControlGeneration != run.Generation || expected.ClockGeneration != clock.WorkerGenerationId ||
            input.Request.SessionId.ScopeId != run.RunId || input.Request.PreparedConfiguration is not null)
            throw new InvalidDataException("BACKTEST.PREPARED_DEPLOYMENT.FRESH_RUN_SCOPE_REQUIRED");
        foreach (var hash in new[] { expected.ResourceScopeSha256, expected.CaseSha256, expected.PreparedDataSha256 })
            if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigitLower))
                throw new InvalidDataException("BACKTEST.PREPARED_DEPLOYMENT.EXPLICIT_SOURCE_IDENTITIES_REQUIRED");
        input.StopRiskPolicy.Validate();
        if (input.Request.Strategies.Length != 4 || input.Request.Strategies.Select(s => s.Kind).Distinct().Count() != 4)
            throw new InvalidDataException("BACKTEST.PREPARED_DEPLOYMENT.FOUR_POLICY_REFERENCES_REQUIRED");
        foreach (var strategy in input.Request.Strategies)
        {
            var workflow = strategy.Workflow ?? throw new InvalidDataException("BACKTEST.PREPARED_DEPLOYMENT.WORKFLOW_REQUIRED");
            if (workflow != EsDailyExecutionCatalog.Workflow(strategy.Kind, input.StopRiskPolicy, workflow.Deployment.Version))
                throw new InvalidDataException("BACKTEST.PREPARED_DEPLOYMENT.STOP_POLICY_WORKFLOW_CONFLICT");
        }
        if (EsDailyDeploymentCommands.Hash(input.Guard) != EsDailyDeploymentCommands.Hash(expected.Guard))
            throw new InvalidDataException("BACKTEST.PREPARED_DEPLOYMENT.GUARD_CONFLICT");
        this.clock = clock; this.expected = expected; this.input = input; this.requireHeldScope = requireHeldScope;
        bodyHash = EsDailyDeploymentCommands.Hash(input);
        requireHeldScope();
    }

    public EsDailyStopRiskPolicy StopRiskPolicy => input.StopRiskPolicy;

    public void RequireCurrent(EsDailyDeploymentRequest request)
    {
        requireHeldScope();
        var actual = request.PreparedConfiguration ?? throw new UnauthorizedAccessException("BACKTEST.PREPARED_DEPLOYMENT.ORIGIN_REQUIRED");
        if (clock.ReplayFrameId is null || clock.ReplayFrameId == Guid.Empty ||
            actual.RunId != expected.RunId || actual.ControlGeneration != expected.ControlGeneration ||
            actual.ClockGeneration != expected.ClockGeneration || actual.ResourceScopeSha256 != expected.ResourceScopeSha256 ||
            actual.CaseSha256 != expected.CaseSha256 || actual.PreparedDataSha256 != expected.PreparedDataSha256 ||
            request.SessionId.ScopeId != expected.RunId)
            throw new UnauthorizedAccessException("BACKTEST.PREPARED_DEPLOYMENT.CURRENT_OWNED_FRAME_REQUIRED");
        if (EsDailyDeploymentCommands.Hash(new BacktestingPreparedDeploymentInput(request with { PreparedConfiguration = null },
                actual.Guard, input.StopRiskPolicy)) != bodyHash)
            throw new UnauthorizedAccessException("BACKTEST.PREPARED_DEPLOYMENT.HELD_BODY_MISMATCH");
    }

    /// <summary>Registers the normal publisher with the explicitly selected existing stop policy.
    /// Registration neither publishes nor activates a deployment.</summary>
    public void Install(IServiceCollection services, Container container, IConfiguration configuration)
    {
        services.RemoveAll<IEsDailyPreparedDeploymentScope>();
        services.AddSingleton<IEsDailyPreparedDeploymentScope>(this);
        container.RegisterInstance<IEsDailyPreparedDeploymentScope>(this);
        services.RemoveAll<EsDailyExecutionCatalogPublisher>();
        services.AddSingleton(provider => new EsDailyExecutionCatalogPublisher(provider.GetRequiredService<IDbContextFactory>(),
            provider.GetRequiredService<IReferenceCommandApi>(), container.GetInstance<IInstrumentDefinitionStore>(),
            provider.GetRequiredService<ILogger<EsDailyExecutionCatalogPublisher>>(), configuration, clock) { StopRiskPolicy = StopRiskPolicy });
    }
}
