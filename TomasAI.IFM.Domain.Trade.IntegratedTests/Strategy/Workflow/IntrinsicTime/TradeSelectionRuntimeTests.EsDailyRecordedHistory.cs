using TomasAI.IFM.Shared.EventSourcing;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

public sealed partial class TradeSelectionRuntimeTests
{
    [Fact]
    public async Task EsDaily_recorded_market_prerequisites_have_verified_receipts_and_real_actor_calibration()
    {
        await using var broker = new TomasAI.IFM.IntegrationTesting.IsolatedIntegrationInfrastructure("esdailyrecorded", includeCql: false);
        await broker.StartBrokerOnlyAsync();
        await using var factory = Host(brokerUrl: broker.NatsUrl, actualMarketData: true);
        _ = factory.CreateClient();
        await IsolatedApplicationStartup.StartAsync(factory.Services);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = timeout.Token;
        var id = new EsDailySessionEntityId(Guid.NewGuid(), new(2026, 12, 1), "ES20261218", "RawWithInitialBarCalibration.v1");
        var roster = await SeedEsDailyRecordedHistoryAsync(factory.Services, id, token);
        var source = factory.Services.GetRequiredService<EsDailySourceReadStore>();
        var history = (await source.HistoryAsync(id.HistoryId, token))!;
        Assert.True(roster.Length > 100);
        Assert.Equal(roster, history.Sessions.Select(value => value.Date));
        var command = new CalculateEsDailyGuardCommand
        {
            CommandId = Guid.NewGuid(), EntityId = id.HistoryId, ExpectedRevision = history.Revision,
            ForecastMonth = id.Date, ExpectedSessions = roster,
            Subject = new(ActorType.Command, CalculateEsDailyGuardCommand.Actor, CalculateEsDailyGuardCommand.Verb, id.HistoryId.Format())
        };
        var actors = factory.Services.GetRequiredService<IActorService>();
        var result = await actors.RequestAsync<CalculateEsDailyGuardCommand, EsDailyHistoryEntityId>(command, token);
        Assert.True(result.Success, result.ErrorMessage);
        var calibrated = (await source.HistoryAsync(id.HistoryId, token))!;
        var guard = Assert.Single(calibrated.Calibrations);
        Assert.Equal(roster, guard.ExpectedSessions);
        Assert.Equal(1, guard.Guard.AtrQ40);
        Assert.Equal(1, guard.Guard.EfficiencyQ40);
        Assert.Equal(roster.Length, guard.Guard.HistoryWaves);
        Assert.True((await actors.RequestAsync<CalculateEsDailyGuardCommand, EsDailyHistoryEntityId>(command, token)).Success);
        Assert.Equal(calibrated.Revision, (await source.HistoryAsync(id.HistoryId, token))!.Revision);
        await global::SupervisorTestLifecycle.ShutdownAsync(factory.Services);
    }

    /// <summary>
    /// Committed synthetic market prerequisites for execution tests. The slow six-month
    /// deployment test separately creates history through the real indicator/session actors.
    /// This helper creates no orders, fills, positions, reservations or financial journals.
    /// </summary>
    static async Task<DateOnly[]> SeedEsDailyRecordedHistoryAsync(IServiceProvider services, EsDailySessionEntityId target, CancellationToken token,
        bool failures = false, string morningChoice = "Default")
    {
        var calendar = services.GetRequiredService<IMarketSessionCalendar>();
        var eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var month = new DateOnly(target.Date.Year, target.Date.Month, 1);
        var roster = new List<DateOnly>();
        var receipts = new List<AcceptEsDailyHistorySessionCommand>();
        var state = new EsDailyHistoryCommandState();
        var transactions = services.GetRequiredService<IPostgresEventTransaction>();
        await transactions.ExecuteOnceAsync(async (database, cancellation) =>
        {
            for (var date = month.AddMonths(-6); date < target.Date; date = date.AddDays(1))
            {
                if (!calendar.IsTradingDate(date)) continue;
                if (date < month) roster.Add(date);
                var open = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(9, 30)), eastern);
                var cutoff = TimeZoneInfo.ConvertTime(calendar.GetSession(date).EndUtc, eastern).TimeOfDay < new TimeSpan(16, 0, 0)
                    ? new TimeOnly(12, 45) : new TimeOnly(15, 55);
                var end = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(cutoff), eastern);
                static long Ns(DateTime time) => (time.Ticks - DateTime.UnixEpoch.Ticks) * 100;
                var session = target with { Date = date };
                var completed = new EsDailySessionHistoryCompletedEvent
                {
                    Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), EntityId = session,
                    Subject = new(ActorType.Event, EsDailySessionHistoryCompletedEvent.Actor, EsDailySessionHistoryCompletedEvent.Verb, session.Format()),
                    Summary = new()
                    {
                        Date = date, Contract = target.Contract, SourceLineage = target.SourceLineage, SourceResolution = "RawTrades.v1",
                        Eligible = true, EligibilityReason = "RecordedSyntheticExecutionPrerequisite", SourceOrdinal = 5, CompletedThroughNs = Ns(end),
                        Waves = failures
                            ? [new(EsDailyHistoryClock.Bull, 1, Ns(open.AddMinutes(2)), Ns(end), false, true),
                               new(EsDailyHistoryClock.Bear, -1, Ns(open.AddMinutes(2)), Ns(end), false, true)]
                            : [new(EsDailyHistoryClock.Bull, 1, Ns(open.AddMinutes(2)), Ns(end), true, true)],
                        MorningRows = [new(Ns(open.AddMinutes(2)), morningChoice == "Default" ? 1 : .001,
                            morningChoice == "Default" ? 1 : 0, 100, 100,
                            morningChoice == "Default" ? 0 : morningChoice == "DownsideFallback" ? .05 : .5)]
                    }
                };
                var numeric = await database.AppendAsync(new EnlistedEventAppend(session.CommandStream, completed.CommandId, completed, 0), cancellation);
                var command = new AcceptEsDailyHistorySessionCommand
                {
                    CommandId = Guid.NewGuid(), EntityId = target.HistoryId, ExpectedRevision = state.Definition?.Revision ?? 0,
                    Subject = new(ActorType.Command, AcceptEsDailyHistorySessionCommand.Actor, AcceptEsDailyHistorySessionCommand.Verb, target.HistoryId.Format()),
                    Session = completed.Summary with { CompletionEventId = completed.Id, CompletionEventLogId = numeric, CompletionStreamVersion = 1 }
                };
                Assert.True(command.Execute(state).Success);
                var fact = state.Events.OfType<EsDailyHistoryStateSnapshottedEvent>().Last();
                await database.AppendAsync(new EnlistedEventAppend(command.StreamId, command.CommandId, fact, command.ExpectedRevision), cancellation);
                state.Events.Clear();
                receipts.Add(command);
            }
            return true;
        }, token);
        var verifier = services.GetRequiredService<EsDailyHistoryReceiptVerifier>();
        foreach (var receipt in receipts) Assert.True(await verifier.VerifyAsync(receipt, token));
        return roster.ToArray();
    }
}
