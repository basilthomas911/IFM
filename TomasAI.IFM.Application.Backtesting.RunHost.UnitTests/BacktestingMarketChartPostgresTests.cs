using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.MarketDataDb.Schema;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class BacktestingMarketChartPostgresTests
{
    sealed class IsolatedPostgresFactAttribute : FactAttribute
    { public IsolatedPostgresFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION") is not { Length: > 0 }) Skip = "Requires a newly provisioned restricted Backtesting chart fixture database."; } }

    [IsolatedPostgresFact, Trait("Category", "SelfContained")]
    public async Task ActualOwningReadPagesPreserveAllKindsConfigurationsAndStableTiesAndExcludeFutureOrForeignRows()
    {
        if (Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") != "Backtesting") throw new InvalidOperationException("Backtesting fixture mode required.");
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION"));
        if (connection.Host != "127.0.0.1" || connection.Port != 15432 || !connection.Database!.StartsWith("ifm_backtest_chart_", StringComparison.Ordinal))
            throw new InvalidOperationException("Only the new dedicated Backtesting chart fixture may be initialized.");
        using var secret = JsonDocument.Parse(Environment.GetEnvironmentVariable("POSTGRES_BACKTEST_KEY")!);
        connection.Username = secret.RootElement.GetProperty("userid").GetString(); connection.Password = secret.RootElement.GetProperty("password").GetString();
        await using var database = new NpgsqlConnection(connection.ConnectionString); await database.OpenAsync();
        await using (var schema = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS market_data;" + MarketDataSchemaDb.CreateStatement, database))
            await schema.ExecuteNonQueryAsync();
        const string seed = """
            INSERT INTO market_data.futures_trade_session_bar(serieskey,timeperiod,yearmonth,marketdataasof,observationid,contractid,valuedate,intervalend,closeprice,iscomplete,isvalid)
            VALUES('ES20261218','OneMinute',202611,'2026-11-04T14:30Z','11111111-1111-1111-1111-111111111111','ES20261218','2026-11-04','2026-11-04T14:30Z',6000,true,true),
                  ('ES20261218','OneMinute',202611,'2026-11-04T14:31Z','11111111-1111-1111-1111-111111111112','ES20261218','2026-11-04','2026-11-04T14:31Z',9999,true,true),
                  ('NQ20261218','OneMinute',202611,'2026-11-04T14:30Z','11111111-1111-1111-1111-111111111113','NQ20261218','2026-11-04','2026-11-04T14:30Z',9999,true,true),
                  ('ES20261218','OneMinute',202611,'2026-11-03T14:30Z','11111111-1111-1111-1111-111111111114','ES20261218','2026-11-03','2026-11-03T14:30Z',9999,true,true);
            INSERT INTO market_data.futures_ema_signal(serieskey,timeperiod,configurationid,yearmonth,marketdataasof,observationid,contractid,valuedate,price,ema20,isvalid)
            VALUES('ES20261218','FiveMinutes','configuration-A',202611,'2026-11-04T14:30Z','22222222-2222-2222-2222-222222222221','ES20261218','2026-11-04',6000,5999,true),
                  ('ES20261218','FiveMinutes','configuration-B',202611,'2026-11-04T14:30Z','22222222-2222-2222-2222-222222222222','ES20261218','2026-11-04',6000,5998,true);
            INSERT INTO market_data.futures_atr_signal(contractid,timeperiod,periodlength,valuedate,timestamp,marketdataasof,observationid,atrvalue,isvalid)
            VALUES('ES20261218','FiveMinutes',14,'2026-11-04','14:30','2026-11-04T14:30Z','33333333-3333-3333-3333-333333333333',15,true);
            INSERT INTO market_data.futures_adx_signal(contractid,timeperiod,periodlength,valuedate,timestamp,marketdataasof,observationid,adxvalue,plusdi,minusdi,isvalid)
            VALUES('ES20261218','OneMinute',14,'2026-11-04','14:30','2026-11-04T14:30Z','44444444-4444-4444-4444-444444444444',25,30,10,true);
            INSERT INTO market_data.futures_vwap_signal(contractid,valuedate,configurationid,asofutc,lasttradeordinal,streamepochid,vwap,isvalid)
            VALUES('ES20261218','2026-11-04','vwap-A','2026-11-04T14:30Z',1,'55555555-5555-5555-5555-555555555555',5997,true);
            INSERT INTO market_data.futures_bollinger_band_signal(serieskey,timeperiod,configurationid,yearmonth,marketdataasof,observationid,contractid,valuedate,price,ema20center,upper20,lower20,iswarm,isvalid)
            VALUES('ES20261218','Daily','bb-default',202611,'2026-11-04T14:30Z','66666666-6666-6666-6666-666666666666','ES20261218','2026-11-04',6000,5998,6004,5992,true,true);
            INSERT INTO market_data.futures_iti_signal(contractid,valuedate,timeperiod,sequenceid,intrinsictime,intrinsictimemode,intrinsictimetrend,intrinsictimegroupid,intrinsicprice)
            VALUES('ES20261218','2026-11-04','Daily',1,'2026-11-04T14:30Z','TrendDirectionChanged','UpTrend',1,6000),
                  ('ES20261218','2026-11-04','Daily',1,'2026-11-04T14:30Z','TrendExtremeChanged','UpTrend',1,6001);
            """;
        await using (var insert = new NpgsqlCommand(seed, database)) await insert.ExecuteNonQueryAsync();
        // The owning provider resolves the restricted Backtesting environment
        // credential itself; inline credentials are intentionally rejected.
        var settings = new DbConnectionSettings(); settings.Add(MarketDataDbContext.MarketDataDbConnection,
            Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION")!, "System.Data.Postgres");
        MarketDataDbContext? market = null;
        var factory = new DbContextFactory(new DbContextResolver(_ => market!));
        market = new(settings, factory, Substitute.For<ISequenceIdGenerator>(), NullLogger<DbProvider>.Instance);
        var cutoff = new DateTimeOffset(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
        var observations = new List<CommittedMarketChartObservation>(); CommittedMarketChartCursor? cursor = null;
        while (true)
        {
            var page = await market.ReadCommittedMarketChartPageAsync("ES20261218", new(2026, 11, 4), cutoff, cursor, 1);
            Assert.InRange(page.Count, 0, 1); if (page.Count == 0) break;
            var row = page.Single(); Assert.True(row.SourceUtc <= cutoff);
            observations.Add(row); cursor = new(row.SourceUtc, row.Kind, row.Identity);
        }
        Assert.Equal(9, observations.Count);
        Assert.Equal(9, observations.Select(row => (row.SourceUtc, row.Kind, row.Identity)).Distinct().Count());
        Assert.Equal(new[] { "adx", "atr", "bollinger", "ema", "iti", "price", "vwap" }, observations.Select(row => row.Kind).Distinct().Order());
        Assert.Equal(2, observations.Count(row => row.Kind == "ema")); Assert.Equal(2, observations.Count(row => row.Kind == "iti"));
        Assert.All(observations, row => { Assert.DoesNotContain("9999", row.PayloadJson); Assert.DoesNotContain("NQ20261218", row.PayloadJson); });
    }
}
