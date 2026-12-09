using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System.Reflection;
using Microsoft.Extensions.FileProviders;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyArchiveImportReaderTests
{
    [Theory]
    [InlineData("2026-11-03", "2026-11-03T23:05:02.5246056Z")]
    [InlineData("2026-03-09", "2026-03-09T22:05:00Z")]
    [InlineData("2026-10-30", "2026-11-01T23:05:00Z")]
    public async Task Completed_previous_operational_session_is_read_before_UTC_midnight(string session, string at)
    {
        using var fixture = new ScopeFixture(DateOnly.Parse(session), DateTimeOffset.Parse(at));
        var result = await fixture.Reader.ReadAsync(fixture.Command, default);
        Assert.Equal(DateOnly.Parse(session), result.Summary.Date);
        Assert.Equal(1, result.Summary.SourceOrdinal);
        // Synthetic scope-only input deliberately has no RTH/cutoff coverage.
        // Acceptance proves archive time authority, never positive strategy eligibility.
        Assert.False(result.Summary.Eligible);
    }

    [Theory]
    [InlineData("2026-11-03", "2026-11-03T21:59:59Z")]
    [InlineData("2026-11-03", "2026-11-03T22:00:00Z")]
    [InlineData("2026-11-04", "2026-11-03T23:05:00Z")]
    [InlineData("2026-11-05", "2026-11-03T23:05:00Z")]
    public async Task Current_operational_or_future_session_is_rejected(string session, string at)
    {
        using var fixture = new ScopeFixture(DateOnly.Parse(session), DateTimeOffset.Parse(at));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Reader.ReadAsync(fixture.Command, default));
        Assert.Equal("ES_DAILY.ARCHIVE_SCOPE_OR_FUTURE_DATA_INVALID", error.Message);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task Prior_value_date_also_requires_actual_session_end_not_after_clock(int endOffsetTicks, bool permitted)
    {
        var at = DateTimeOffset.Parse("2026-11-03T23:05:00Z");
        var calendar = new SessionEndCalendar(at.AddTicks(endOffsetTicks));
        using var fixture = new ScopeFixture(new(2026, 11, 3), at, calendar);
        if (permitted)
            Assert.Equal(1, (await fixture.Reader.ReadAsync(fixture.Command, default)).Summary.SourceOrdinal);
        else
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Reader.ReadAsync(fixture.Command, default));
            Assert.Equal("ES_DAILY.ARCHIVE_SCOPE_OR_FUTURE_DATA_INVALID", error.Message);
        }
    }

    [Theory]
    [InlineData("manifest")]
    [InlineData("trades")]
    [InlineData("warmup")]
    [InlineData("scope")]
    [InlineData("future")]
    [InlineData("disabled")]
    [InlineData("live")]
    public async Task Unapproved_changed_or_future_archive_is_rejected_before_calculation(string change)
    {
        var directory=Path.Combine(Path.GetTempPath(),"ifm-esdaily-import-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            var raw=Path.Combine(directory,"trades.csv");var seed=Path.Combine(directory,"warmup.csv");
            await File.WriteAllTextAsync(raw,"original raw file");await File.WriteAllTextAsync(seed,"original seed file");
            string Hash(string path)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
            var date=change=="future"?new DateOnly(2099,6,1):new DateOnly(2026,6,1);
            var path=Path.Combine(directory,"manifest.json");
            await File.WriteAllTextAsync(path,JsonSerializer.Serialize(new { Entries=new[] { new { Key="session",Date=date.ToString("yyyy-MM-dd"),Contract="ES20260618",
                TradesPath=raw,TradesSha256=Hash(raw),WarmupPath=seed,WarmupSha256=Hash(seed) } } }));
            var hash=Hash(path);
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            { ["EsDailyArchiveBootstrap:Enabled"]=change=="disabled"?"false":"true",["EsDailyArchiveBootstrap:ManifestPath"]=path,["EsDailyArchiveBootstrap:ManifestSha256"]=hash }).Build();
            if(change=="manifest")await File.AppendAllTextAsync(path," ");
            if(change=="trades")await File.AppendAllTextAsync(raw,"changed");
            if(change=="warmup")await File.AppendAllTextAsync(seed,"changed");
            var environment=new TestEnvironment();
            var broker=DispatchProxy.Create<ITradeBroker,BrokerProxy>();
            ((BrokerProxy)(object)broker).Environment=change=="live"?BrokerEnvironment.Live:BrokerEnvironment.Emulator;
            var reader=new EsDailyArchiveImportReader(config,environment,broker,new CmeFuturesMarketSessionCalendar(),TimeProvider.System);
            var command=new ImportEsDailyArchiveSessionCommand { ManifestSha256=hash,EntryKey="session",
                EntityId=new(Guid.NewGuid(),date,change=="scope"?"NQ20260618":"ES20260618","RawWithInitialBarCalibration.v1") };
            var error=await Record.ExceptionAsync(()=>reader.ReadAsync(command,default));
            Assert.True(error is InvalidOperationException or InvalidDataException,error?.ToString());
        }
        finally
        {
            if(!Path.GetFullPath(directory).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Unexpected test cleanup path.");
            Directory.Delete(directory,true);
        }
    }
    /// <summary>Clearly synthetic, scope-only CSVs. No actors, provider, database,
    /// financial preparation, order or execution service is reachable.</summary>
    sealed class ScopeFixture : IDisposable
    {
        readonly string directory = Path.Combine(Path.GetTempPath(), "ifm-esdaily-clock-scope-" + Guid.NewGuid().ToString("N"));
        public EsDailyArchiveImportReader Reader { get; }
        public ImportEsDailyArchiveSessionCommand Command { get; }
        public ScopeFixture(DateOnly date, DateTimeOffset at, IMarketSessionCalendar? calendar = null)
        {
            calendar ??= new CmeFuturesMarketSessionCalendar();
            Directory.CreateDirectory(directory);
            var bounds = calendar.GetSession(date);
            var raw = Path.Combine(directory, "synthetic-scope-only-trades.csv");
            var seed = Path.Combine(directory, "synthetic-scope-only-warmup.csv");
            File.WriteAllText(raw, "event_ns,price,size,instrument,action\n" +
                $"{EsDailyArchiveReplay.Ns(bounds.StartUtc.AddMinutes(1).UtcDateTime)},1000,1,10252,T\n");
            var bars = new System.Text.StringBuilder("start,end,open,high,low,close,volume,last\n");
            for (var index = 200; index > 0; index--)
            {
                var start = bounds.StartUtc.AddMinutes(-5 * index); var end = start.AddMinutes(5);
                bars.AppendLine($"{start:O},{end:O},1000,1001,999,1000,1,{end.AddSeconds(-1):O}");
            }
            File.WriteAllText(seed, bars.ToString());
            string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
            var path = Path.Combine(directory, "manifest.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new { Entries = new[] { new {
                Key = "scope-only", Date = date.ToString("yyyy-MM-dd"), Contract = "ES20261218", InstrumentId = 10252,
                TradesPath = raw, TradesSha256 = Hash(raw), WarmupPath = seed, WarmupSha256 = Hash(seed),
                FlattenMinute = 955, OriginalRows = 1, Eligible = false, EligibilityReason = "SyntheticScopeFixtureOnly",
                OriginalArchiveSha256s = new[] { new string('a', 64) }, OriginalProofSha256 = new string('b', 64),
                SourceFormat = "SyntheticScopeFixtureOnly" } } }));
            var hash = Hash(path);
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["EsDailyArchiveBootstrap:Enabled"] = "true", ["EsDailyArchiveBootstrap:ManifestPath"] = path,
                ["EsDailyArchiveBootstrap:ManifestSha256"] = hash }).Build();
            var broker = DispatchProxy.Create<ITradeBroker, BrokerProxy>();
            ((BrokerProxy)(object)broker).Environment = BrokerEnvironment.Emulator;
            Reader = new(config, new TestEnvironment(), broker, calendar, new FixedClock(at));
            Command = new() { ManifestSha256 = hash, EntryKey = "scope-only",
                EntityId = new(Guid.NewGuid(), date, "ES20261218", "RawWithInitialBarCalibration.v1") };
        }
        public void Dispose()
        {
            if (!Path.GetFullPath(directory).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected scope fixture cleanup path.");
            Directory.Delete(directory, true);
        }
    }
    sealed class FixedClock(DateTimeOffset at) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => at;
    }
    sealed class SessionEndCalendar(DateTimeOffset end) : IMarketSessionCalendar
    {
        readonly CmeFuturesMarketSessionCalendar calendar = new();
        public DateOnly GetValueDate(DateTimeOffset at) => calendar.GetValueDate(at);
        public bool IsTradingDate(DateOnly date) => calendar.IsTradingDate(date);
        public MarketSessionBounds GetSession(DateOnly date) => calendar.GetSession(date) with { EndUtc = end };
    }
    sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "EsDailyArchiveImportUnitTests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
    public class BrokerProxy : DispatchProxy
    {
        public BrokerEnvironment Environment;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => method?.Name == "get_Environment" ? Environment : throw new NotSupportedException("Archive validation must not use any order/broker method.");
    }
}
