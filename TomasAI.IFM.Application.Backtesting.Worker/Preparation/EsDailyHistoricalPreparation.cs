using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

public sealed record EsDailyHistoricalPreparationInput(int Version, string ManifestPath, long ManifestBytes,
    string ManifestSha256, DateOnly ValueDate, string Contract, Guid HistoryScope, string SourceLineage,
    string AccountAlias, int PortfolioId, int FundId, EsDailyStopRiskPolicy? StopRiskPolicy = null,
    bool PrepareSingleActor = false);

/// <summary>Rebuilds genuine historical business authority in the fresh run via
/// existing import, history, calibration, publication and assignment actors.
/// No financial history, synthetic wave, order or precomputed guard is imported.</summary>
public sealed class EsDailyHistoricalPreparation(EsDailyHistoricalPreparationInput input, ReplayTimeProvider clock,
    IActorService actors, IParameterSetsApi parameters, ITradeBroker broker, IMarketSessionCalendar calendar,
    EsDailyDeploymentStore deployments, ILogger<EsDailyHistoricalPreparation> logger) : IApplicationStartupPreparation
{
    static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    public async Task PrepareAsync(ApplicationStartupContext context, CancellationToken token)
    {
        if (input.Version != 1 || input.ValueDate != context.ValueDate || input.HistoryScope == Guid.Empty
            || input.AccountAlias != broker.AccountAlias || broker.Environment != BrokerEnvironment.Emulator
            || input.PortfolioId <= 0 || input.FundId <= 0 || input.Contract is not { Length: 10 }
            || !input.Contract.StartsWith("ES", StringComparison.Ordinal) || input.SourceLineage != "RawWithInitialBarCalibration.v1"
            || input.ManifestBytes is < 8 or > 1024 * 1024 || calendar.GetValueDate(clock.GetUtcNow()) != input.ValueDate
            || clock.ReplayFrameId is null)
            throw new InvalidOperationException("BACKTEST.HISTORY.PREPARATION_SCOPE_INVALID");
        var month = new DateOnly(input.ValueDate.Year, input.ValueDate.Month, 1);
        var first = month.AddMonths(-6);
        await using var source = await VerifiedReplayArchive.OpenAsync(input.ManifestPath, input.ManifestBytes, input.ManifestSha256, token);
        using var document = await JsonDocument.ParseAsync(source.Input, cancellationToken: token);
        var manifest = document.RootElement;
        if (manifest.GetProperty("Version").GetString() != "ES.Daily.LocalArchiveManifest.v1"
            || !manifest.GetProperty("HistoricalOnly").GetBoolean() || manifest.GetProperty("NetworkAccess").GetBoolean()
            || manifest.GetProperty("GuardCalibrationStart").GetDateTime().Date != first.ToDateTime(TimeOnly.MinValue)
            || manifest.GetProperty("GuardCalibrationEndExclusive").GetDateTime().Date != month.ToDateTime(TimeOnly.MinValue))
            throw new InvalidDataException("BACKTEST.HISTORY.PINNED_PRIOR_SIX_MONTHS_REQUIRED");
        var entries = manifest.GetProperty("Entries").EnumerateArray().Select(row => new
        {
            Date = DateOnly.Parse(row.GetProperty("Date").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
            Key = row.GetProperty("Key").GetString()!, Contract = row.GetProperty("Contract").GetString()!
        }).ToArray();
        var expected = Enumerable.Range(0, input.ValueDate.DayNumber - first.DayNumber)
            .Select(offset => first.AddDays(offset)).Where(calendar.IsTradingDate).ToArray();
        if (entries.Length is < 1 or > 250 || entries.Select(row => row.Date).Distinct().Count() != entries.Length
            || entries.Any(row => row.Date < first || row.Date >= input.ValueDate)
            || expected.Any(date => !entries.Any(row => row.Date == date)))
            throw new InvalidDataException("BACKTEST.HISTORY.COMPLETE_CAUSAL_ROSTER_REQUIRED");
        var historyId = new EsDailyHistoryEntityId(input.HistoryScope, input.SourceLineage);
        await ReplayHistoryImportBatcher.ExecuteAsync(entries.Where(row => calendar.IsTradingDate(row.Date)).OrderBy(row => row.Date),async (entry, importToken) =>
        {
            var id = new EsDailySessionEntityId(input.HistoryScope, entry.Date, entry.Contract, input.SourceLineage);
            var command = new ImportEsDailyArchiveSessionCommand
            {
                EntityId = id, ManifestSha256 = input.ManifestSha256, EntryKey = entry.Key,
                CommandId = Stable($"archive-import|{id.Format()}|{input.ManifestSha256}"),
                Subject = new(ActorType.Command, ActivateEsDailySessionCommand.Actor, ImportEsDailyArchiveSessionCommand.Verb, id.Format())
            };
            var result = await actors.RequestAsync<ImportEsDailyArchiveSessionCommand, EsDailySessionEntityId>(command, importToken);
            if (!result.Success) throw new InvalidOperationException($"BACKTEST.HISTORY.IMPORT_FAILED:{entry.Date}:{result.ErrorMessage}");
        },async (batch, handoffToken) =>
        {
            await UntilAsync(async waitToken =>
            {
                var committed=await HistoryAsync(historyId,waitToken,allowNotFound:true);
                return committed is not null && batch.All(entry=>committed.Sessions.Any(session=>session.Date==entry.Date));
            },$"history handoffs {batch[0].Date} through {batch[^1].Date}",handoffToken);
            foreach(var entry in batch) logger.LogInformation("Backtesting genuine history committed for {Date}; prior-session preparation only, no orders.",entry.Date);
        },token);
        var history = await HistoryAsync(historyId, token) ?? throw new InvalidOperationException("BACKTEST.HISTORY.COMMITTED_HISTORY_REQUIRED");
        var roster = expected.Where(date => date < month).ToArray();
        if (history.Sessions.Any(session => session.Date >= input.ValueDate)
            || expected.Any(date => !history.Sessions.Any(session => session.Date == date)))
            throw new InvalidDataException("BACKTEST.HISTORY.COMMITTED_ROSTER_MISMATCH");
        var sessionId = new EsDailySessionEntityId(input.HistoryScope, input.ValueDate, input.Contract, input.SourceLineage);
        var deployment = new EsDailyDeploymentId(Stable($"initial-deployment|{input.HistoryScope:N}|{month:yyyy-MM}"));
        var assignment = await parameters.AssignmentAsync(EsDailyParameterScopeModel.Create(input.AccountAlias, input.FundId, input.PortfolioId), token);
        if (!assignment.Success || assignment.Value is null) throw new InvalidOperationException("BACKTEST.HISTORY.ASSIGNMENT_READ_FAILED");
        EsDailyStrategyKind[] kinds = input.PrepareSingleActor
            ? [EsDailyStrategyKind.MorningBull, EsDailyStrategyKind.MorningBear, EsDailyStrategyKind.AfternoonBullFade, EsDailyStrategyKind.AfternoonBearExtension]
            : [EsDailyStrategyKind.MorningBull, EsDailyStrategyKind.AfternoonBullFade, EsDailyStrategyKind.AfternoonBearExtension];
        var request = new BeginEsDailyDeploymentCommand
        {
            CommandId = Stable($"begin|{deployment.Format()}"), EntityId = deployment,
            Subject = new(ActorType.Command, BeginEsDailyDeploymentCommand.Actor, BeginEsDailyDeploymentCommand.Verb, deployment.Format()),
            Request = new()
            {
                SessionId = sessionId, PublishExecutionCatalog = true, ExpectedAssignmentRevision = assignment.Value.Revision,
                Portfolio = new() { ParameterSetId = input.HistoryScope, Version = 1, Enabled = true,
                    AccountAlias = input.AccountAlias, PortfolioId = input.PortfolioId, FundId = input.FundId },
                Strategies = kinds.Select(kind => EsDailyStrategyParameterSet.Create(kind) with
                {
                    ParameterSetId = EsDailyExecutionCatalog.Id("strategy/" + kind), Version = 1, Kind = kind,
                    Workflow = EsDailyExecutionCatalog.Workflow(kind, input.StopRiskPolicy), EntryWindows = kind switch
                    { EsDailyStrategyKind.MorningBull or EsDailyStrategyKind.MorningBear => [new(570, 660)], EsDailyStrategyKind.AfternoonBullFade => [new(810, 900)], _ => [new(810, 900), new(900, 945)] }
                }).ToArray(),
                Filter = new() { ParameterSetId = EsDailyExecutionCatalog.Id("filter"), Version = 1 },
                GuardSetId = EsDailyExecutionCatalog.Id("guard"), GuardVersion = 1,
                GuardCalculation = new()
                {
                    CommandId = Stable($"guard|{deployment.Format()}"), EntityId = historyId, ExpectedRevision = history.Revision,
                    ForecastMonth = month, ExpectedSessions = roster,
                    Subject = new(ActorType.Command, CalculateEsDailyGuardCommand.Actor, CalculateEsDailyGuardCommand.Verb, historyId.Format())
                },
                Activation = new()
                {
                    SourceEpoch = Stable($"source|{sessionId.Format()}"),
                    RthOpenUtc = TimeZoneInfo.ConvertTimeToUtc(input.ValueDate.ToDateTime(new TimeOnly(9, 30)), Eastern),
                    FlattenUtc = EsDailySessionCoordinator.FlattenAt(calendar, input.ValueDate), CalendarVersion = "ES.Daily.ExchangeCalendar.v1"
                }
            }
        };
        if (await deployments.ReadAsync(deployment, token) is { } existing)
        {
            // Calibration and assignment may already have advanced. Reuse their
            // original mutation request after checking every other frozen input.
            var comparable = request.Request with
            {
                GuardCalculation = request.Request.GuardCalculation with { ExpectedRevision = existing.Request.GuardCalculation.ExpectedRevision },
                ExpectedAssignmentRevision = existing.Request.ExpectedAssignmentRevision
            };
            if (EsDailyDeploymentCommands.Hash(comparable) != EsDailyDeploymentCommands.Hash(existing.Request))
                throw new InvalidOperationException("BACKTEST.HISTORY.EXISTING_DEPLOYMENT_INPUT_CHANGED");
            request = request with { Request = existing.Request };
        }
        var accepted = await actors.RequestAsync<BeginEsDailyDeploymentCommand, EsDailyDeploymentId>(request, token);
        if (!accepted.Success) throw new InvalidOperationException("BACKTEST.HISTORY.DEPLOYMENT_FAILED:" + accepted.ErrorMessage);
        if (input.PrepareSingleActor)
        {
            await UntilAsync(async ct => (await deployments.ReadAsync(deployment,ct))?.Receipt.Phase == EsDailyDeploymentPhase.Assigned,
                "single actor policy preparation",token);
            return;
        }
        await UntilAsync(async waitToken =>
        {
            var result = await actors.RequestAsync<EsDailySessionDefinition, GetEsDailySessionQuery>(new()
            { Session = sessionId, Subject = new(ActorType.Query, GetEsDailySessionQuery.Actor, GetEsDailySessionQuery.Verb, sessionId.Format()) }, waitToken);
            if (!result.Success && result.ErrorMessage == "ES_DAILY.SESSION_NOT_FOUND") return false;
            if (!result.Success) throw new InvalidOperationException("BACKTEST.HISTORY.ACTIVATION_READ_FAILED:" + result.ErrorMessage);
            return result.Value is { Activation.CaptureOnly: false } active && active.Id == sessionId;
        }, $"deployment activation {deployment.Format()}", token);
        logger.LogInformation("Backtesting ES/Daily three-policy bundle published, assigned and activated from genuine prior history; trading remains gated by operational readiness.");
    }
    async Task<EsDailyHistoryDefinition?> HistoryAsync(EsDailyHistoryEntityId id, CancellationToken token, bool allowNotFound = false)
    {
        var result = await actors.RequestAsync<EsDailyHistoryDefinition, GetEsDailyHistoryQuery>(new()
        { History = id, Subject = new(ActorType.Query, GetEsDailyHistoryQuery.Actor, GetEsDailyHistoryQuery.Verb, id.Format()) }, token);
        // Command acceptance precedes its durable history handoff. Only this
        // exact absent-history response is retryable while awaiting that handoff;
        // storage, transport and validation failures remain visible.
        if (!result.Success && allowNotFound && result.ErrorMessage == "ES_DAILY.HISTORY_NOT_FOUND") return null;
        if (!result.Success) throw new InvalidOperationException("BACKTEST.HISTORY.READ_FAILED:" + result.ErrorMessage);
        return result.Value;
    }
    static async Task UntilAsync(Func<CancellationToken, Task<bool>> complete, string stage, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            // Cancellation reaches the actual query, and its completion is joined
            // before this preparation frame can return. An abandoned WaitAsync
            // must not leave a query publishing under a completed causal parent.
            while (!await complete(deadline.Token).ConfigureAwait(false))
                await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        { throw new TimeoutException("BACKTEST.HISTORY.PREPARATION_TIMEOUT:" + stage, error); }
    }
    static Guid Stable(string value) => new(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 16));
}
