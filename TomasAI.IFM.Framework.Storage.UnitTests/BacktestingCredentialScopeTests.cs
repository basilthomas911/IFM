using System;
using System.Collections.Generic;
using Xunit;

namespace TomasAI.IFM.Framework.Storage.UnitTests;

public sealed class BacktestingCredentialScopeTests
{
    [Fact]
    public void BacktestingNeverFallsBackToDevelopmentOrTestCredentials()
    {
        var environment = new Dictionary<string, string?>
        {
            ["DOTNET_ENVIRONMENT"] = "Backtesting", ["ASPNETCORE_ENVIRONMENT"] = "Backtesting",
            ["POSTGRES_DEV_KEY"] = "{\"userid\":\"development\",\"password\":\"secret-development\"}",
            ["POSTGRES_TEST_KEY"] = "{\"userid\":\"test\",\"password\":\"secret-test\"}"
        };
        var failure = Assert.Throws<InvalidOperationException>(() => DatabaseCredentialResolver.Resolve(DatabaseProvider.Postgres, environment.GetValueOrDefault));
        Assert.Contains("POSTGRES_BACKTEST_KEY", failure.Message);
        Assert.DoesNotContain("secret-", failure.Message);
    }

    [Fact]
    public void ResolvedIdentityExposesOnlyProfileAndPrincipal()
    {
        var environment = new Dictionary<string, string?>
        {
            ["DOTNET_ENVIRONMENT"] = "Backtesting",
            ["POSTGRES_BACKTEST_KEY"] = "{\"userid\":\"ifm_backtest_control\",\"password\":\"never-display-this\"}"
        };
        var identity = DatabaseCredentialIdentity.Postgres(environment.GetValueOrDefault);
        Assert.Equal("Backtesting", identity.RuntimeEnvironment);
        Assert.Equal("ifm_backtest_control", identity.UserId);
        Assert.DoesNotContain("never-display-this", identity.ToString());
    }

    [Fact]
    public void ConflictingBacktestingAndDevelopmentSelectionsAreRejected() =>
        Assert.Throws<InvalidOperationException>(() => DatabaseCredentialResolver.ResolveRuntimeEnvironment("Backtesting", "Development"));
}
