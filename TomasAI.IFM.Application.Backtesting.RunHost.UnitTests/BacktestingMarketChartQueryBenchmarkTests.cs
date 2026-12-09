using System.Diagnostics;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.MarketDataDb.Schema;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Synthetic owning-query component measurement; never starts actors, replay, providers or orders.</summary>
public sealed class BacktestingMarketChartQueryBenchmarkTests
{
    sealed class GenuineReadOnlyFactAttribute : FactAttribute
    {
        public GenuineReadOnlyFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_GENUINE_CHART_QUERY_CONNECTION") is not { Length: > 0 })
                Skip = "Explicit preserved run read-only query comparison only.";
        }
    }

    [GenuineReadOnlyFact, Trait("Category", "SelfContained")]
    public async Task OptimizedOwningQueryMatchesOriginalQueryOnPreservedGenuineSeedRows()
    {
        if (Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") != "Backtesting")
            throw new InvalidOperationException("Backtesting read-only mode required.");
        var raw = Environment.GetEnvironmentVariable("IFM_GENUINE_CHART_QUERY_CONNECTION")!;
        var connection = new NpgsqlConnectionStringBuilder(raw)
        { Options = "-c default_transaction_read_only=on -c statement_timeout=1500", MaxPoolSize = 2, CommandTimeout = 2 };
        if (connection.Host != "127.0.0.1" || connection.Port != 15432 ||
            !connection.Database!.StartsWith("ifm_backtest_", StringComparison.Ordinal))
            throw new InvalidOperationException("Only preserved dedicated Backtesting data may be read.");
        var settings = new DbConnectionSettings();
        settings.Add(MarketDataDbContext.MarketDataDbConnection, connection.ConnectionString, "System.Data.Postgres");
        MarketDataDbContext? market = null;
        var factory = new DbContextFactory(new DbContextResolver(_ => market!));
        market = new(settings, factory, Substitute.For<ISequenceIdGenerator>(), NullLogger<DbProvider>.Instance);
        using var secret = JsonDocument.Parse(Environment.GetEnvironmentVariable("POSTGRES_BACKTEST_KEY")!);
        connection.Username = secret.RootElement.GetProperty("userid").GetString();
        connection.Password = secret.RootElement.GetProperty("password").GetString();
        await using var database = new NpgsqlConnection(connection.ConnectionString); await database.OpenAsync();
        var oldSql = await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("IFM_SYNTHETIC_CHART_QUERY_BASELINE_SQL")!);
        var cutoff = DateTimeOffset.Parse("2026-11-03T23:05:02.5246056Z");
        CommittedMarketChartCursor? cursor = null; var results = new List<object>(); var total = 0;
        for (var pageIndex = 0; pageIndex < 100; pageIndex++)
        {
            var clock = Stopwatch.StartNew();
            var page = await market.ReadCommittedMarketChartPageAsync("ES20261218", new(2026, 11, 4), cutoff, cursor, 2048);
            clock.Stop();
            await using var old = new NpgsqlCommand(oldSql, database);
            old.Parameters.Add(new() { Value = "ES20261218" }); old.Parameters.Add(new() { Value = new DateOnly(2026, 11, 4) });
            old.Parameters.Add(new() { Value = cutoff.UtcDateTime });
            old.Parameters.Add(new() { Value = cursor?.SourceUtc.UtcDateTime ?? DateTime.UnixEpoch });
            old.Parameters.Add(new() { Value = cursor?.Kind ?? "" }); old.Parameters.Add(new() { Value = cursor?.Identity ?? "" });
            old.Parameters.Add(new() { Value = 2048 });
            var original = new List<CommittedMarketChartObservation>();
            await using (var reader = await old.ExecuteReaderAsync())
                while (await reader.ReadAsync()) original.Add(new(new DateTimeOffset(reader.GetDateTime(0), TimeSpan.Zero),
                    reader.GetString(1), reader.GetString(2), reader.GetString(3)));
            var digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(page)));
            var oldDigest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(original)));
            Assert.Equal(oldDigest, digest);
            results.Add(new { Page = pageIndex, Count = page.Count, Milliseconds = clock.Elapsed.TotalMilliseconds,
                RowSha256 = digest, OriginalRowSha256 = oldDigest, Kinds = page.Select(row => row.Kind).Distinct().Order().ToArray() });
            total += page.Count; if (page.Count == 0) break;
            var last = page.Last(); cursor = new(last.SourceUtc, last.Kind, last.Identity);
        }
        Assert.True(total > 0);
        await File.WriteAllTextAsync(Environment.GetEnvironmentVariable("IFM_GENUINE_CHART_QUERY_REPORT")!,
            JsonSerializer.Serialize(new { Kind = "GenuinePreservedRunReadOnlyQueryParity", TotalRows = total,
                CapturedLogicalUtc = cutoff, Results = results, Writes = false, ApiStarted = false },
                new JsonSerializerOptions { WriteIndented = true }));
    }

    sealed class SyntheticQueryBenchmarkFactAttribute : FactAttribute
    {
        public SyntheticQueryBenchmarkFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_SYNTHETIC_CHART_QUERY_BENCHMARK") != "1")
                Skip = "Explicit isolated synthetic PostgreSQL query benchmark only.";
        }
    }

    [SyntheticQueryBenchmarkFact, Trait("Category", "SelfContained")]
    public async Task MeasureActualOwningPagesAcrossOneHundredTwentyThousandSyntheticCommittedRows()
    {
        if (Environment.GetEnvironmentVariable("IFM_SYNTHETIC_CHART_QUERY_EXPORT_ONLY") is { Length: > 0 } export)
        {
            var sql = (string)typeof(MarketDataDbSql).GetField("ReadCommittedMarketChartPage",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetRawConstantValue()!;
            await File.WriteAllTextAsync(export, sql);
            return;
        }
        if (Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") != "Backtesting")
            throw new InvalidOperationException("Backtesting fixture mode required.");
        var raw = Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION")!;
        var connection = new NpgsqlConnectionStringBuilder(raw);
        if (connection.Host != "127.0.0.1" || connection.Port != 15432 ||
            !connection.Database!.StartsWith("ifm_backtest_chart_", StringComparison.Ordinal))
            throw new InvalidOperationException("Only a new isolated Backtesting chart fixture may be seeded.");
        using var secret = JsonDocument.Parse(Environment.GetEnvironmentVariable("POSTGRES_BACKTEST_KEY")!);
        connection.Username = secret.RootElement.GetProperty("userid").GetString();
        connection.Password = secret.RootElement.GetProperty("password").GetString();
        var seedClock = Stopwatch.StartNew();
        await using (var database = new NpgsqlConnection(connection.ConnectionString))
        {
            await database.OpenAsync();
            await using (var schema = new NpgsqlCommand("CREATE SCHEMA market_data;" + MarketDataSchemaDb.CreateStatement, database))
                await schema.ExecuteNonQueryAsync();
            const string seed = """
                INSERT INTO market_data.futures_trade_session_bar(serieskey,timeperiod,yearmonth,marketdataasof,observationid,contractid,valuedate,intervalend,closeprice,iscomplete,isvalid)
                SELECT 'ES20261218','OneMinute',202611,t,md5('price-'||i)::uuid,'ES20261218','2026-11-04',t,6000+i%100,true,true
                FROM (SELECT i,'2026-11-04T00:00Z'::timestamptz+i*interval '1 second' t FROM generate_series(1,20000) i) s;
                INSERT INTO market_data.futures_ema_signal(serieskey,timeperiod,configurationid,yearmonth,marketdataasof,observationid,contractid,valuedate,price,ema20,isvalid)
                SELECT 'ES20261218','FiveMinutes','benchmark-ema',202611,t,md5('ema-'||i)::uuid,'ES20261218','2026-11-04',6000+i%100,5999+i%100,true
                FROM (SELECT i,'2026-11-04T00:00Z'::timestamptz+i*interval '1 second' t FROM generate_series(1,20000) i) s;
                INSERT INTO market_data.futures_atr_signal(contractid,timeperiod,periodlength,valuedate,timestamp,marketdataasof,observationid,atrvalue,isvalid)
                SELECT 'ES20261218','FiveMinutes',14,'2026-11-04',t::time,t,md5('atr-'||i)::uuid,15+i%10,true
                FROM (SELECT i,'2026-11-04T00:00Z'::timestamptz+i*interval '1 second' t FROM generate_series(1,20000) i) s;
                INSERT INTO market_data.futures_adx_signal(contractid,timeperiod,periodlength,valuedate,timestamp,marketdataasof,observationid,adxvalue,plusdi,minusdi,isvalid)
                SELECT 'ES20261218','OneMinute',14,'2026-11-04',t::time,t,md5('adx-'||i)::uuid,25,30,10,true
                FROM (SELECT i,'2026-11-04T00:00Z'::timestamptz+i*interval '1 second' t FROM generate_series(1,20000) i) s;
                INSERT INTO market_data.futures_vwap_signal(contractid,valuedate,configurationid,asofutc,lasttradeordinal,streamepochid,vwap,isvalid)
                SELECT 'ES20261218','2026-11-04','benchmark-vwap',t,i,'55555555-5555-5555-5555-555555555555',5997+i%100,true
                FROM (SELECT i,'2026-11-04T00:00Z'::timestamptz+i*interval '1 second' t FROM generate_series(1,20000) i) s;
                INSERT INTO market_data.futures_iti_signal(contractid,valuedate,timeperiod,sequenceid,intrinsictime,intrinsictimemode,intrinsictimetrend,intrinsictimegroupid,intrinsicprice)
                SELECT 'ES20261218','2026-11-04','Daily',i,t,'TrendExtremeChanged','UpTrend',1,6000+i%100
                FROM (SELECT i,'2026-11-04T00:00Z'::timestamptz+i*interval '1 second' t FROM generate_series(1,20000) i) s;
                ANALYZE;
                """;
            await using var insert = new NpgsqlCommand(seed, database) { CommandTimeout = 60 };
            await insert.ExecuteNonQueryAsync();
        }
        seedClock.Stop();
        var settings = new DbConnectionSettings();
        // Match the production chart reader's actual physical SQL watchdog and independent pool bound.
        var queryConnection = new NpgsqlConnectionStringBuilder(raw)
        { Options = "-c statement_timeout=1500", MaxPoolSize = 2, CommandTimeout = 2 };
        settings.Add(MarketDataDbContext.MarketDataDbConnection, queryConnection.ConnectionString, "System.Data.Postgres");
        MarketDataDbContext? market = null;
        var factory = new DbContextFactory(new DbContextResolver(_ => market!));
        market = new(settings, factory, Substitute.For<ISequenceIdGenerator>(), NullLogger<DbProvider>.Instance);
        var cutoff = new DateTimeOffset(2026, 11, 4, 23, 0, 0, TimeSpan.Zero);
        var samples = new List<object>(); var elapsed = new List<double>(); var failures = new List<object>();
        var baselinePath = Environment.GetEnvironmentVariable("IFM_SYNTHETIC_CHART_QUERY_BASELINE_SQL");
        var baselineSql = baselinePath is null ? null : await File.ReadAllTextAsync(baselinePath);
        await using var baselineConnection = new NpgsqlConnection(connection.ConnectionString);
        if (baselineSql is not null) await baselineConnection.OpenAsync();
        CommittedMarketChartCursor? cursor = null;
        // Twenty actual pages exercise changing cursors. Repeat first/deeper pages on a warm pool.
        for (var index = 0; index < 24; index++)
        {
            if (index is 12 or 18) cursor = null;
            var startCursor = cursor;
            var before = GC.GetTotalAllocatedBytes(true); var clock = Stopwatch.StartNew();
            try
            {
                var page = await market.ReadCommittedMarketChartPageAsync("ES20261218", new(2026, 11, 4), cutoff, cursor, 2048);
                clock.Stop(); var allocated = GC.GetTotalAllocatedBytes(false) - before;
                Assert.Equal(2048, page.Count);
                var digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(page)));
                string? baselineDigest = null;
                if (baselineSql is not null)
                {
                    // Old SQL is used ONLY to compare exact rows, outside the timed owning query.
                    // Its longer component-only limit does not change any product watchdog.
                    await using var baseline = new NpgsqlCommand(baselineSql, baselineConnection) { CommandTimeout = 10 };
                    baseline.Parameters.Add(new() { Value = "ES20261218" });
                    baseline.Parameters.Add(new() { Value = new DateOnly(2026, 11, 4) });
                    baseline.Parameters.Add(new() { Value = cutoff.UtcDateTime });
                    baseline.Parameters.Add(new() { Value = startCursor?.SourceUtc.UtcDateTime ?? DateTime.UnixEpoch });
                    baseline.Parameters.Add(new() { Value = startCursor?.Kind ?? "" });
                    baseline.Parameters.Add(new() { Value = startCursor?.Identity ?? "" });
                    baseline.Parameters.Add(new() { Value = 2048 });
                    var original = new List<CommittedMarketChartObservation>();
                    await using var reader = await baseline.ExecuteReaderAsync();
                    while (await reader.ReadAsync()) original.Add(new(new DateTimeOffset(reader.GetDateTime(0), TimeSpan.Zero),
                        reader.GetString(1), reader.GetString(2), reader.GetString(3)));
                    baselineDigest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(original)));
                    Assert.Equal(baselineDigest, digest);
                }
                var last = page.Last(); cursor = new(last.SourceUtc, last.Kind, last.Identity);
                elapsed.Add(clock.Elapsed.TotalMilliseconds);
                samples.Add(new { Index = index, ColdPool = index == 0, Milliseconds = clock.Elapsed.TotalMilliseconds,
                    AllocatedBytes = allocated, Count = page.Count, From = startCursor, Through = cursor,
                    RowSha256 = digest, BaselineRowSha256 = baselineDigest });
            }
            catch (Exception error)
            {
                clock.Stop(); failures.Add(new { Index = index, Milliseconds = clock.Elapsed.TotalMilliseconds,
                    Type = error.GetType().Name, SqlState = (error as PostgresException)?.SqlState });
                // Timeout is measured evidence, not permission to repeatedly load the shared server.
                break;
            }
        }
        var sorted = elapsed.Order().ToArray();
        var report = new { Kind = "SyntheticDatabaseQueryComponentOnly", SyntheticRows = 120000, RowsPerKind = 20000,
            Kinds = new[] { "price", "ema", "atr", "adx", "vwap", "iti" }, PageSize = 2048,
            SqlStatementBudgetMilliseconds = 1500, ProviderCommandBudgetSeconds = 2, SeedMilliseconds = seedClock.Elapsed.TotalMilliseconds,
            QueryCount = elapsed.Count, Failures = failures, MinimumMilliseconds = sorted.FirstOrDefault(),
            MedianMilliseconds = sorted.Length == 0 ? 0 : sorted[sorted.Length / 2],
            P95Milliseconds = sorted.Length == 0 ? 0 : sorted[(int)Math.Ceiling(sorted.Length * .95) - 1],
            MaximumMilliseconds = sorted.LastOrDefault(), Samples = samples,
            ProductionPerformanceProof = false, ApiStarted = false, LiveOrders = false, PaidData = false };
        var path = Environment.GetEnvironmentVariable("IFM_SYNTHETIC_CHART_QUERY_REPORT")!;
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Assert.Empty(failures);
        Assert.Equal(24, elapsed.Count);
    }
}
