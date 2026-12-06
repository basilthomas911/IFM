using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.Framework.Storage.SchemaDb;
using TomasAI.IFM.IntegrationTesting;

namespace TomasAI.IFM.Framework.Storage.IntegratedTests;

public sealed class SchemaDbContextIntegrationTests
{
    [Fact]
    public async Task Additive_reruns_and_readability_validation_preserve_existing_history()
    {
        await using var infrastructure = new IsolatedIntegrationInfrastructure("framework-schema-additive", includeCql: false);
        await infrastructure.StartAsync();
        var schema = new TestSchema(infrastructure.PostgresConnectionString);
        await schema.CreateAsync(["parent"]);
        await using var connection = new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(infrastructure.PostgresConnectionString);
        await connection.OpenAsync();
        await ExecuteAsync(connection, "INSERT INTO schema_parent VALUES (7, 'original history');");
        // The caller's selection order must not override the declared dependencies.
        await schema.CreateAsync(["child", "parent"]);
        await ExecuteAsync(connection, "INSERT INTO schema_child VALUES (11, 7);");
        await schema.CreateAllAsync();
        await schema.CreateAllAsync();
        Assert.Equal(2, await schema.ValidateTablesAsync());
        await Assert.ThrowsAsync<ArgumentException>(() => schema.RecreateAsync(["parent", "unknown"]));
        await Assert.ThrowsAsync<ArgumentException>(() => schema.RecreateAsync(["parent", "parent"]));
        await using var read = new NpgsqlCommand("SELECT payload FROM schema_parent WHERE id=7 AND EXISTS (SELECT 1 FROM schema_child WHERE parent_id=7);", connection);
        Assert.Equal("original history", await read.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Explicit_recreate_and_drop_use_reverse_dependency_order_only_in_the_disposable_database()
    {
        await using var infrastructure = new IsolatedIntegrationInfrastructure("framework-schema-order", includeCql: false);
        await infrastructure.StartAsync();
        var schema = new TestSchema(infrastructure.PostgresConnectionString);
        await schema.CreateAllAsync();
        await schema.RecreateAsync(["child", "parent"]);
        Assert.Equal(2, await schema.ValidateTablesAsync());
        await schema.DropAllAsync();
        await using var connection = new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(infrastructure.PostgresConnectionString);
        await connection.OpenAsync();
        await using var read = new NpgsqlCommand("SELECT to_regclass('schema_parent') IS NULL AND to_regclass('schema_child') IS NULL;", connection);
        Assert.Equal(true, await read.ExecuteScalarAsync());
    }

    static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    sealed class TestSchema(string connection)
        : SchemaDbContext<TestSchema>(new DbConnectionSetting("schema", connection, "System.Data.Postgres"), NullLogger<DbProvider>.Instance)
    {
        protected override IReadOnlyList<SchemaObjectDefinition> Definitions =>
        [
            new("parent", "CREATE TABLE IF NOT EXISTS schema_parent(id bigint PRIMARY KEY, payload text NOT NULL);", "DROP TABLE schema_parent;"),
            new("child", "CREATE TABLE IF NOT EXISTS schema_child(id bigint PRIMARY KEY, parent_id bigint REFERENCES schema_parent(id));", "DROP TABLE schema_child;")
        ];
    }
}
