using System;
using Xunit;
using TomasAI.IFM.Application.Storage.BacktestingDb;
using TomasAI.IFM.Application.Storage.BacktestingDb.Schema;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Storage.UnitTests;

public sealed class BacktestingControlBoundaryTests
{
    static Func<string, string?> Scope(string runtime = "Backtesting", string principal = "ifm_backtest_control") => name => name switch
    {
        "DOTNET_ENVIRONMENT" or "ASPNETCORE_ENVIRONMENT" => runtime,
        "POSTGRES_BACKTEST_KEY" or "POSTGRES_DEV_KEY" => "{\"userid\":\"" + principal + "\",\"password\":\"not-used\"}",
        _ => null
    };
    static IDbConnectionSettings Settings(string connection, string provider = "System.Data.Postgres") =>
        new DbConnectionSettings().Add(BacktestingDbContext.ConnectionName, connection, provider);

    [Fact]
    public void ControlRepositoryIsExcludedFromDefaultAssemblyDiscovery()
    {
        Assert.True(typeof(BacktestingDbContext).IsDefined(typeof(ExplicitRepositoryRegistrationAttribute), false));
        Assert.DoesNotContain(typeof(BacktestingDbContext), ObjectRepositoryDiscovery.Discover([typeof(BacktestingDbContext).Assembly]));
        Assert.DoesNotContain(typeof(BacktestingSchemaDb), ObjectRepositoryDiscovery.Discover([typeof(BacktestingDbContext).Assembly]));
    }

    [Theory]
    [InlineData("Host=127.0.0.1;Port=5432;Database=ifm_backtest_control")]
    [InlineData("Host=127.0.0.1;Port=15432;Database=ifm_application_development")]
    [InlineData("Host=127.0.0.1;Port=15432;Database=ifm_backtest_any_run")]
    [InlineData("Host=127.0.0.1;Port=15432;Database=ifm_backtest_control;Username=ifm_backtest_runtime")]
    [InlineData("Host=127.0.0.1;Port=15432;Database=ifm_backtest_control;Username=ifm_backtest_admin")]
    [InlineData("Host=remote;Port=15432;Database=ifm_backtest_control")]
    public void DevelopmentRunAndAdministrativeConnectionsCannotBackTheControlStore(string connection) =>
        Assert.Throws<InvalidOperationException>(() => Settings(connection).BacktestingControlConnection(Scope()));

    [Fact]
    public void NoFallbackToOtherNamedDatabaseConnections()
    {
        var settings = new DbConnectionSettings().Add("TradeDbConnection", "Host=127.0.0.1;Database=development", "System.Data.Postgres");
        Assert.ThrowsAny<Exception>(() => settings.BacktestingControlConnection());
    }

    [Fact]
    public void DedicatedExplicitControlIdentityIsAcceptedWithoutOpeningAConnection()
    {
        var settings = Settings("Host=127.0.0.1;Port=15432;Database=ifm_backtest_control");
        Assert.Same(settings[BacktestingDbContext.ConnectionName], settings.BacktestingControlConnection(Scope()));
    }

    [Theory]
    [InlineData("Development", "ifm_backtest_control")]
    [InlineData("Backtesting", "ifm_backtest_runtime")]
    [InlineData("Backtesting", "ifm_backtest_admin")]
    public void ControlStoreRequiresBacktestingCredentialScopeAndControlPrincipal(string runtime, string principal) =>
        Assert.Throws<InvalidOperationException>(() => Settings("Host=127.0.0.1;Port=15432;Database=ifm_backtest_control")
            .BacktestingControlConnection(Scope(runtime, principal)));

    [Fact]
    public void WrongProviderCannotBypassTheControlBoundary() =>
        Assert.Throws<InvalidOperationException>(() => Settings("not-a-connection", "System.Data.ScyllaDb").BacktestingControlConnection());

    [Fact]
    public void ControlSchemaCannotBeDroppedThroughSchemaReset()
    {
        Assert.DoesNotContain("DROP", BacktestingSchemaSql.Drop, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("RAISE EXCEPTION", BacktestingSchemaSql.Drop);
        Assert.Contains("one_active_backtesting_run", BacktestingSchemaSql.Create);
        Assert.Contains("operation_id uuid NOT NULL UNIQUE", BacktestingSchemaSql.Create);
    }
}
