using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Shared.DownloadLog;
using TomasAI.IFM.Domain.MarketData.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Shared.QueryParameters;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.MarketCondition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyCalendarPreparationTests
{
    static readonly DateTime At = new(2026, 11, 4, 14, 33, 0, DateTimeKind.Utc);
    static readonly EsDailyParameterReference Portfolio = new(Guid.Parse("86632904-85a9-45eb-9d3f-a3d025219643"), 1,
        "strategy-workflow.es-daily-portfolio", new string('a', 64));

    [Theory]
    [InlineData(EsDailyPolicyIds.Morning)]
    [InlineData(EsDailyPolicyIds.BullFade)]
    [InlineData(EsDailyPolicyIds.BearExtension)]
    public async Task Explicit_selected_profile_preparation_makes_verified_empty_window_available_without_legacy_worker(string policy)
    {
        var outcome = new MarketDataDownloadOutcome
        {
            Dataset = MarketDataDownloadDataset.EconomicCalendar, Provider = "FMP", Scope = "US", ValueDate = DateOnly.FromDateTime(At),
            ImportCommandId = Guid.NewGuid(), SourceTerminalEventId = Guid.NewGuid(), RequestedAtUtc = At.AddHours(-1),
            StartedAtUtc = At.AddHours(-1), FinishedAtUtc = At.AddHours(-1), Status = MarketDataDownloadStatus.Completed,
            DownloadedRecordCount = 0, PersistedRecordCount = 0
        };
        var row = new MarketDataDownloadLogReadModel(outcome, MarketDataDownloadOutcome.LoggingCommandId(outcome.ImportCommandId), outcome.ComputeHash(), At.AddMinutes(-5));
        await QualifyAsync(policy, At, [row], [], true);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("stale")]
    [InlineData("future-projection")]
    public async Task Missing_stale_or_future_calendar_authority_cannot_be_promoted_by_selected_preparation(string failure)
    {
        var finished = failure == "stale" ? At.AddDays(-2) : At.AddHours(-1);
        var outcome = new MarketDataDownloadOutcome
        {
            Dataset = MarketDataDownloadDataset.EconomicCalendar, Provider = "FMP", Scope = "US", ValueDate = DateOnly.FromDateTime(At),
            ImportCommandId = Guid.NewGuid(), SourceTerminalEventId = Guid.NewGuid(), RequestedAtUtc = finished.AddSeconds(-1),
            StartedAtUtc = finished, FinishedAtUtc = finished, Status = MarketDataDownloadStatus.Completed,
            DownloadedRecordCount = 0, PersistedRecordCount = 0
        };
        var row = new MarketDataDownloadLogReadModel(outcome, MarketDataDownloadOutcome.LoggingCommandId(outcome.ImportCommandId), outcome.ComputeHash(),
            failure == "future-projection" ? At.AddTicks(1) : finished);
        await QualifyAsync(EsDailyPolicyIds.Morning, At, failure == "missing" ? [] : [row], [], false);
    }

    sealed class OriginalCalendarFactAttribute : FactAttribute
    {
        public OriginalCalendarFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_CONTROLLED_ES_FIXTURES") is not { Length: > 0 })
                Skip = "Requires explicitly selected local controlled fixture referencing original accepted calendar bytes.";
        }
    }

    [OriginalCalendarFact]
    public async Task Original_recorded_calendar_and_download_outcomes_cover_all_three_planned_entry_times()
    {
        var fixture = Path.Combine(Environment.GetEnvironmentVariable("IFM_CONTROLLED_ES_FIXTURES")!, "morning-bull", "SYNTHETIC-controlled-es-dataset-v1.json");
        using var dataset = JsonDocument.Parse(await File.ReadAllBytesAsync(fixture));
        var originalFacts = new List<(DateTime AsOf, EconomicCalendarsImportedCompleteEvent Fact)>();
        var sources = new[] { dataset.RootElement.GetProperty("EconomicCalendar") }
            .Concat(dataset.RootElement.GetProperty("AdditionalEconomicCalendars").EnumerateArray());
        foreach (var source in sources)
        {
            var bytes = await File.ReadAllBytesAsync(source.GetProperty("Path").GetString()!);
            Assert.Equal(source.GetProperty("Bytes").GetInt64(), bytes.LongLength);
            Assert.Equal(source.GetProperty("Sha256").GetString(), Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));
            using var original = JsonDocument.Parse(bytes);
            var asOf = original.RootElement.GetProperty("AsOfUtc").GetDateTime();
            foreach (var row in original.RootElement.GetProperty("Rows").EnumerateArray())
            {
                var fact = EventLogMessagePackCodec.Shared.Deserialize<EconomicCalendarsImportedCompleteEvent>(row.GetProperty("EventVersion").GetInt64(),
                    Convert.FromBase64String(row.GetProperty("EventPayloadBase64").GetString()!));
                fact.DownloadOutcome!.Validate(); Assert.True(fact.DownloadOutcome.FinishedAtUtc <= asOf);
                originalFacts.Add((asOf, fact));
            }
        }
        foreach (var policy in new[] { EsDailyPolicyIds.Morning, EsDailyPolicyIds.BullFade, EsDailyPolicyIds.BearExtension })
        {
            var at = policy == EsDailyPolicyIds.Morning ? At : new DateTime(2026, 11, 4, 18, 30, 0, DateTimeKind.Utc);
            var selected = originalFacts.Where(value => value.AsOf <= at).GroupBy(value => value.Fact.DownloadOutcome!.ValueDate)
                .Select(group => group.OrderByDescending(value => value.Fact.DownloadOutcome!.RequestedAtUtc).First()).ToArray();
            var rows = selected.Select(value =>
            {
                var outcome = value.Fact.DownloadOutcome!;
                // New local projection time follows actual replay admission;
                // original provider request/outcome timestamps remain unchanged.
                var projectedAt = value.AsOf < At.AddMinutes(-8) ? At.AddMinutes(-8) : value.AsOf;
                return new MarketDataDownloadLogReadModel(outcome, MarketDataDownloadOutcome.LoggingCommandId(outcome.ImportCommandId), outcome.ComputeHash(), projectedAt);
            }).ToArray();
            var facts = selected.Select(value => value.Fact).ToArray();
            var result = await QualifyAsync(policy, at, rows, facts.SelectMany(fact => fact.EconomicCalendars).ToArray(), true);
            Assert.Equal(MarketEventRiskStatus.Clear, result.Status);
            Console.WriteLine($"ORIGINAL_CALENDAR policy={policy} at={at:O} coverage={result.DownloadEvidence!.Reason} eventState={result.Status} event={result.EventId}");
        }
    }

    static async Task<MarketConditionEventRiskState> QualifyAsync(string policy, DateTime at, MarketDataDownloadLogReadModel[] rows,
        EconomicCalendarReadModel[] calendars, bool covered)
    {
        var db = Substitute.For<IMarketDataDbContext>();
        db.GetEconomicCalendarsAsync(Arg.Any<EconomicCalendarDateRange>(), Arg.Any<CancellationToken>()).Returns(calendars.ToList());
        var storage = Substitute.For<IDbContextFactory>(); storage.MarketDataDb.Returns(db);
        var logs = Substitute.For<IDownloadLogQueryApi>();
        logs.GetHistoryAsync(Arg.Any<MarketDataDownloadPartition>(), 1, null, Arg.Any<CancellationToken>()).Returns(call =>
        {
            var partition = call.Arg<MarketDataDownloadPartition>();
            return new ServiceOk<MarketDataDownloadHistoryResult>(new(rows.Where(row => row.Outcome.Scope == partition.Scope
                && row.Outcome.ValueDate == partition.ValueDate).ToArray(), null));
        });
        var adapter = new MarketConditionEventRiskAdapter(storage, logs, preparedOnly: true);
        var p = EsDailyMarketPermission.Create(Portfolio, policy);
        var binding = new MarketConditionAssessmentBinding { Parameters = p, PayloadSha256 = MarketConditionAssessmentHash.Parameters(p) };
        var config = new MarketConditionEventRiskConfiguration
        { HighImpactBeforeMinutes = p.HighImpactBeforeMinutes, HighImpactAfterMinutes = p.HighImpactAfterMinutes,
            RateDecisionBeforeMinutes = p.RateDecisionBeforeMinutes, RateDecisionAfterMinutes = p.RateDecisionAfterMinutes };
        Assert.Equal(MarketEventRiskStatus.Unknown, (await adapter.ReadOnceAsync(config, at, default)).Status);
        Assert.Empty(logs.ReceivedCalls());
        await EsDailyMarketPermission.PrepareInputsAsync(adapter, binding, at, default);
        var reads = logs.ReceivedCalls().Count();
        var result = await adapter.ReadOnceAsync(config, at, default);
        Assert.Equal(covered, result.DownloadEvidence!.CoverageConfirmed);
        Assert.Equal(reads, logs.ReceivedCalls().Count()); // live assessment remains prepared-only
        if (!covered) Assert.Equal(MarketEventRiskStatus.Unknown, result.Status);
        else Assert.Contains(result.Status, new[] { MarketEventRiskStatus.Clear, MarketEventRiskStatus.Blocked });
        return result;
    }
}
