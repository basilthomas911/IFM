using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Framework.Storage.SchemaDb;
using Xunit;

namespace TomasAI.IFM.Framework.Storage.UnitTests.SchemaDb;

public sealed class SchemaDbContextTests
{
    [Fact]
    public void Managed_metadata_preserves_definition_order_and_returns_defensive_snapshots()
    {
        var schema = new TestSchema([
            new("parent", "CREATE TABLE IF NOT EXISTS parent (id bigint PRIMARY KEY); CREATE TABLE child (id bigint);", ""),
            new("index", "CREATE INDEX lookup ON parent(id); CREATE TABLE IF NOT EXISTS parent (id bigint);", ""),
            new("qualified", "CREATE TABLE audit.events (id bigint);", "")]);
        Assert.Equal(new[] { "parent", "index", "qualified" }, schema.ManagedObjects);
        Assert.Equal(new[] { "parent", "child", "audit.events" }, schema.ManagedTables);
        ((string[])schema.ManagedObjects)[0] = "changed";
        ((string[])schema.ManagedTables)[0] = "changed";
        Assert.Equal("parent", schema.ManagedObjects[0]);
        Assert.Equal("parent", schema.ManagedTables[0]);
    }

    [Fact]
    public async Task Invalid_selections_fail_before_any_provider_operation()
    {
        var schema = new TestSchema([new("history", "CREATE TABLE history(id bigint);", "DROP TABLE history;")]);
        await Assert.ThrowsAsync<ArgumentNullException>(() => schema.CreateAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => schema.CreateAsync(["history", "history"]));
        await Assert.ThrowsAsync<ArgumentException>(() => schema.CreateAsync(["unknown"]));
        await Assert.ThrowsAsync<ArgumentNullException>(() => schema.RecreateAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => schema.RecreateAsync(["history", "history"]));
        await Assert.ThrowsAsync<ArgumentException>(() => schema.RecreateAsync(["history", "unknown"]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new TestSchema([]).ValidateTablesAsync());
    }

    [Theory]
    [InlineData("COLUMN already exists", true)]
    [InlineData("connection refused", false)]
    [InlineData("already timed out", false)]
    public void Only_declared_already_applied_errors_are_accepted(string message, bool expected)
    {
        var definition = new SchemaObjectDefinition("column", "ALTER TABLE history ADD label text;", "", ["column already exists"]);
        Assert.Equal(expected, new InvalidOperationException(message).IsAlreadyApplied(definition));
        Assert.False(new InvalidOperationException(message).IsAlreadyApplied(definition with { AlreadyAppliedErrorFragments = null }));
        Assert.False(new InvalidOperationException(message).IsAlreadyApplied(definition with { AlreadyAppliedErrorFragments = [] }));
    }

    sealed class TestSchema(IReadOnlyList<SchemaObjectDefinition> definitions)
        : SchemaDbContext<TestSchema>(new DbConnectionSetting("test", "Host=unused", "System.Data.Postgres"), NullLogger<DbProvider>.Instance)
    {
        protected override IReadOnlyList<SchemaObjectDefinition> Definitions => definitions;
    }
}
