using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using TomasAI.IFM.Application.Storage.IntegrationTests.TradePlanDb;
using TomasAI.IFM.Application.Storage.MarketDataDb.Schema;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.Shared.Storage;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.MarketDataDb;

[Collection("PostgreSQL plan atomicity")]
public sealed class IndicatorCalculationMetadataMigrationTests(PostgresTradePlanFixture fixture)
{
    [Theory]
    [InlineData("futures_atr_signal")]
    [InlineData("futures_adx_signal")]
    public async Task Normal_startup_upgrade_preserves_existing_rows_and_allows_calculation_provenance(string table)
    {
        var settings = new DbConnectionSettings().Add("MarketDataDbConnection", fixture.Connection, "System.Data.Postgres");
        var schema = new MarketDataSchemaDb(settings, NullLogger<DbProvider>.Instance);
        await schema.CreateAllAsync();
        await using var connection = new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(fixture.Connection);
        await connection.OpenAsync();
        var contract = "MIGRATION-" + Guid.NewGuid().ToString("N");
        // Only the disposable PostgreSQL fixture is downgraded to the existing-development shape.
        await using (var legacy = new NpgsqlCommand($"""
            ALTER TABLE market_data.{table} DROP COLUMN calculatedat;
            ALTER TABLE market_data.{table} DROP COLUMN calculatedatutcticks;
            INSERT INTO market_data.{table} (contractid, valuedate, timeperiod, periodlength, timestamp)
            VALUES (@contract, '2026-12-09', 'FiveMinutes', 14, '14:00:00');
            """, connection))
        {
            legacy.Parameters.AddWithValue("contract", contract);
            await legacy.ExecuteNonQueryAsync();
        }
        try
        {
            await schema.CreateAsync(["indicator_calculation_metadata"]);
            await schema.CreateAsync(["indicator_calculation_metadata"]);
            var at = new DateTime(2026, 12, 9, 19, 0, 0, DateTimeKind.Utc);
            await using var update = new NpgsqlCommand($"""
                UPDATE market_data.{table} SET calculatedat=@at, calculatedatutcticks=@ticks
                WHERE contractid=@contract RETURNING calculatedat, calculatedatutcticks;
                """, connection);
            update.Parameters.AddWithValue("at", at);
            update.Parameters.AddWithValue("ticks", at.Ticks);
            update.Parameters.AddWithValue("contract", contract);
            await using var reader = await update.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(at, reader.GetDateTime(0));
            Assert.Equal(at.Ticks, reader.GetInt64(1));
            Assert.False(await reader.ReadAsync());
        }
        finally
        {
            await schema.CreateAsync(["indicator_calculation_metadata"]);
            await using var cleanup = new NpgsqlCommand($"DELETE FROM market_data.{table} WHERE contractid=@contract", connection);
            cleanup.Parameters.AddWithValue("contract", contract);
            await cleanup.ExecuteNonQueryAsync();
        }
    }
}
