using System.Security.Cryptography;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Shared.DownloadLog;
using TomasAI.IFM.Domain.MarketData.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayEconomicCalendarImportTests
{
    static readonly DateTimeOffset Now = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    static readonly DateOnly Date = new(2026, 11, 4);
    // Synthetic facts only qualify validation and normal-command routing.
    static EconomicCalendarsImportedCompleteEvent Fact() => new()
    {
        Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), EntityId = new(Now.UtcDateTime.Date, "ZZ", "ImportEconomicCalendars"),
        CountryCodes = ["US"], ImportedDate = Now.UtcDateTime.Date,
        EconomicCalendars = [new() { EventDate = Now.UtcDateTime.AddHours(1), CountryCode = "US", EventName = "Synthetic scheduled release" }]
    };
    static EconomicCalendarsImportedCompleteEvent Complete()
    {
        var fact = Fact();
        return fact with { DownloadOutcome = new()
        {
            Dataset = MarketDataDownloadDataset.EconomicCalendar, ValueDate = Date, Scope = "US",
            ImportCommandId = fact.CommandId, SourceTerminalEventId = fact.Id, RequestedAtUtc = Now.UtcDateTime.AddHours(-1),
            StartedAtUtc = Now.UtcDateTime.AddHours(-1), FinishedAtUtc = Now.UtcDateTime.AddMinutes(-59),
            Status = MarketDataDownloadStatus.Completed, DownloadedRecordCount = 1, PersistedRecordCount = 1
        } };
    }
    static ReplayEconomicCalendarImport.CalendarArchive Archive(EconomicCalendarsImportedCompleteEvent fact) => new(1,
        "OriginalAcceptedEconomicCalendarEvents", Now, [new(Date, fact.DownloadOutcome!.RequestedAtUtc, fact.DownloadOutcome.FinishedAtUtc,
            fact.CommandId, fact.Id, fact.DownloadOutcome.ComputeHash(), 42, 1,
            $"market-data/economic-calendar/accepted/{fact.CommandId:N}", typeof(EconomicCalendarsImportedCompleteEvent).AssemblyQualifiedName!,
            Convert.ToBase64String(new EventLogMessagePackCodec(compressed: true).Serialize(fact)))]);
    sealed class Fixture : IDisposable
    {
        public readonly IActorService Actors = Substitute.For<IActorService>();
        public readonly IDownloadLogCommandApi Downloads = Substitute.For<IDownloadLogCommandApi>();
        readonly string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        public Fixture()
        {
            Actors.RequestAsync<ApplyEconomicCalendarsImportCommand, EconomicCalendarId>(Arg.Any<ApplyEconomicCalendarsImportCommand>(), Arg.Any<CancellationToken>())
                .Returns(new ServiceResult<Guid>(Guid.NewGuid()));
            Downloads.RecordAsync(Arg.Any<MarketDataDownloadOutcome>(), Arg.Any<CancellationToken>())
                .Returns(new ServiceResult<GuidResult>(new GuidResult(Guid.NewGuid())));
        }
        public async Task<ReplayEconomicCalendarImport> Open(ReplayEconomicCalendarImport.CalendarArchive archive)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(archive); await File.WriteAllBytesAsync(path, bytes);
            return await ReplayEconomicCalendarImport.OpenAsync(path, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)),
                new(Now, new(Guid.NewGuid(), 1)), Actors, Downloads, default);
        }
        public void Dispose() => File.Delete(path);
    }
    static FmpMarketDataImportRequest Request() => new(Date, Date, false, true, ["US"]);

    [Fact]
    public async Task ReusesOriginalFactsAndDeterministicCommandIdentitiesOnRetry()
    {
        using var fixture = new Fixture(); var fact = Complete(); var importer = await fixture.Open(Archive(fact));
        for (var i = 0; i < 2; i++) Assert.Equal(1, (await importer.ImportAsync(Request())).SubmittedCommands);
        await fixture.Actors.Received(2).RequestAsync<ApplyEconomicCalendarsImportCommand, EconomicCalendarId>(
            Arg.Is<ApplyEconomicCalendarsImportCommand>(command => command.CommandId == fact.Id && command.Accepted.Id == fact.Id
                && command.Accepted.EventId == 42 && command.Accepted.DownloadOutcome == fact.DownloadOutcome), Arg.Any<CancellationToken>());
        await fixture.Downloads.Received(2).RecordAsync(fact.DownloadOutcome!, Arg.Any<CancellationToken>());
    }
    [Theory]
    [InlineData("future")] [InlineData("hash")] [InlineData("identity")] [InlineData("duplicate")]
    public async Task RejectsFutureTamperedOrDuplicateEvidenceBeforeBusinessCommands(string fault)
    {
        using var fixture = new Fixture(); var archive = Archive(Complete()); var row = archive.Rows.Single();
        archive = fault switch
        {
            "future" => archive with { AsOfUtc = Now.AddSeconds(1) },
            "hash" => archive with { Rows = [row with { PayloadSha256 = new('0', 64) }] },
            "identity" => archive with { Rows = [row with { SourceTerminalEventId = Guid.NewGuid() }] },
            _ => archive with { Rows = [row, row] }
        };
        await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Open(archive));
        Assert.Empty(fixture.Actors.ReceivedCalls());
    }
    [Fact]
    public async Task EntireRangeAndNoProviderFallbackValidatedBeforeFirstCommand()
    {
        using var fixture = new Fixture(); var importer = await fixture.Open(Archive(Complete()));
        await Assert.ThrowsAsync<ReplayNoCoverageException>(() => importer.ImportAsync(Request() with { ToInclusive = Date.AddDays(1) }));
        await Assert.ThrowsAsync<ReplayNoCoverageException>(() => importer.ImportAsync(Request() with { IncludeTreasury = true }));
        Assert.Empty(fixture.Actors.ReceivedCalls()); Assert.Empty(fixture.Downloads.ReceivedCalls());
    }
    [Fact]
    public async Task FailedCoverageCommitRemainsObservableAndRetryReusesTheAcceptedIdentity()
    {
        using var fixture = new Fixture(); var importer = await fixture.Open(Archive(Complete()));
        fixture.Downloads.RecordAsync(Arg.Any<MarketDataDownloadOutcome>(), Arg.Any<CancellationToken>())
            .Returns(new ServiceResult<GuidResult>(123, "Controlled commit failure"));
        await Assert.ThrowsAsync<IOException>(() => importer.ImportAsync(Request()));
        Assert.Single(fixture.Actors.ReceivedCalls());
    }
}
