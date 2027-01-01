using MessagePack;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Publishes explicit prepared configuration through the unchanged normal command owner.
/// It never recalculates/imports history, activates a session or declares financial readiness.</summary>
public sealed class BacktestingPreparedDeploymentBootstrap(IServiceProvider services, ReplayTimeProvider clock,
    BacktestingPreparedDeploymentScope scope)
{
    readonly object gate = new();
    Guid commandId;
    Task<EsDailyDeploymentDefinition>? publication;

    public Task<EsDailyDeploymentDefinition> ImportAsync(BeginEsDailyDeploymentCommand command,
        TimeSpan maximumWait, CancellationToken token)
    {
        if (maximumWait <= TimeSpan.Zero || maximumWait > TimeSpan.FromSeconds(30))
            throw new ArgumentOutOfRangeException(nameof(maximumWait));
        // The normal message codec freezes setup before the first asynchronous read.
        var frozen = MessagePackSerializer.Deserialize<BeginEsDailyDeploymentCommand>(MessagePackSerializer.Serialize(command));
        scope.RequireCurrent(frozen.Request);
        lock (gate)
        {
            if (publication is not null)
            {
                if (commandId != frozen.CommandId) throw new InvalidOperationException("BACKTEST.PREPARED_DEPLOYMENT.ONE_IMPORT_REQUIRED");
                return publication;
            }
            commandId = frozen.CommandId;
            return publication = ImportCoreAsync(frozen, maximumWait, token);
        }
    }

    async Task<EsDailyDeploymentDefinition> ImportCoreAsync(BeginEsDailyDeploymentCommand command,
        TimeSpan maximumWait, CancellationToken token)
    {
        var bootstrap = ActorSystemBootstrap.For(services.GetRequiredService<IActorSupervisor>());
        if (!bootstrap.IsComplete || !bootstrap.BusinessIsActive)
            throw new InvalidOperationException("BACKTEST.PREPARED_DEPLOYMENT.ACTUAL_BUSINESS_FRAME_REQUIRED");
        MessageOrigins.ForPublication(command, clock);
        using var deadline = new CancellationTokenSource(maximumWait, TimeProvider.System);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
        var accepted = await services.GetRequiredService<IActorService>()
            .RequestAsync<BeginEsDailyDeploymentCommand, EsDailyDeploymentId>(command, stop.Token).ConfigureAwait(false);
        if (!accepted.Success) throw new InvalidOperationException("BACKTEST.PREPARED_DEPLOYMENT.NORMAL_COMMAND_REJECTED");
        var store = services.GetRequiredService<EsDailyDeploymentStore>();
        while (true)
        {
            scope.RequireCurrent(command.Request);
            var actual = await store.ReadAsync(command.EntityId, stop.Token).ConfigureAwait(false);
            if (actual is not null && EsDailyDeploymentCommands.Hash(actual.Request) != EsDailyDeploymentCommands.Hash(command.Request))
                throw new InvalidDataException("BACKTEST.PREPARED_DEPLOYMENT.ORIGINAL_REQUEST_CHANGED");
            if (actual?.Receipt.Phase == EsDailyDeploymentPhase.Activated || actual?.Receipt.Guard is not null || actual?.Receipt.Activation is not null)
                throw new InvalidDataException("BACKTEST.PREPARED_DEPLOYMENT.UNEXPECTED_HISTORY_OR_ACTIVATION");
            if (actual is { Receipt.Phase: EsDailyDeploymentPhase.Assigned, Receipt.Portfolio: not null,
                    Receipt.AssignmentRevision: > 0, Receipt.MarketPermissionVersion: 1 }) return actual;
            await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, stop.Token).ConfigureAwait(false);
        }
    }
}
