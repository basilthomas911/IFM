using System.Collections.Immutable;
using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Portfolio.Shared.Identities;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;

public sealed class NormalAuditDriverGuardTests
{
    static SnapshotRuntimeProfileBinding Recipe() => new(new(1, "NormalAuditComponent.v1", EsDailyProfile.FeedIntegration,
        null!, new string('a', 64), new("NormalAuditComponent.Resources.v1", true, true, false, "NonExecuting", ["AuditProjection"]),
        new("SinglePreparation.v1", 1, 1048576), new(1000, 4, 4), ImmutableDictionary<string, string>.Empty,
        new(null!, ImmutableDictionary<string, TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerPinnedFile>.Empty)),
        null!, new("NormalAuditComponent.v1", true, false), new string('b', 64));
    static NormalAuditOwnedAdmission Admission() => new(new(1, "NormalAuditComponent.v1", new string('b', 64), true),
        null!, null!, null!, [EsDailyAuditEventFactory.StreamForGroup("controlled")], 8, 8, 5);

    [Fact]
    public void ExplicitComponentRecipeShapeIsAcceptedWithoutInvokingOrClaimingResourceReadiness()
        => NormalAuditOwningDriver.ValidateRecipe(Recipe(), Admission());

    [Theory]
    [InlineData("native")]
    [InlineData("no_nats")]
    [InlineData("no_postgres")]
    [InlineData("financial")]
    [InlineData("broker")]
    [InlineData("no_sdk")]
    [InlineData("generic_profile")]
    public void IncompatibleRuntimeRecipeIsRejectedBeforeAnyResolution(string change)
    {
        var b = Recipe(); var manifest = b.Manifest;
        b = change switch
        {
            "native" => b with { Manifest = manifest with { Recipe = manifest.Recipe with { RequiresNativeMarketData = true } } },
            "no_nats" => b with { Manifest = manifest with { Recipe = manifest.Recipe with { RequiresNats = false } } },
            "no_postgres" => b with { Manifest = manifest with { Recipe = manifest.Recipe with { RequiresPostgres = false } } },
            "financial" => b with { Capability = new("NormalAuditComponent.v1", true, true) },
            "broker" => b with { Manifest = manifest with { Recipe = manifest.Recipe with { BrokerRoute = "Executing" } } },
            "no_sdk" => b with { Manifest = manifest with { Sdk = null } },
            _ => b with { Manifest = manifest with { ProfileId = "SnapshotDecision.Runtime.v1" } }
        };
        Assert.Throws<InvalidDataException>(() => NormalAuditOwningDriver.ValidateRecipe(b, Admission()));
    }

    [Theory]
    [InlineData(0, 8, 5)] [InlineData(33, 8, 5)] [InlineData(8, 0, 5)]
    [InlineData(8, 257, 5)] [InlineData(8, 8, 0)] [InlineData(8, 8, 251)]
    public void UnboundedEventOrPollInputsAreRejected(int events, int polls, int milliseconds)
        => Assert.Throws<InvalidDataException>(() => NormalAuditOwningDriver.ValidateRecipe(Recipe(),
            Admission() with { MaximumEvents = events, MaximumPolls = polls, PollMilliseconds = milliseconds }));

    [Fact]
    public void LegacyPortfolioReaderAlwaysFailsAndRecordsBoundedlyInsteadOfReturningFinancialData()
    {
        var reader = new DenyPortfolioFundOrderReader();
        for (var i = 0; i < 100; ++i)
            Assert.Throws<InvalidOperationException>(() => { _ = reader.ReadOrderAsync(new PortfolioFundId(1, 2), i, new CancellationToken(true)); });
        Assert.Equal(100, reader.Attempts);
        Assert.Equal(16, reader.Diagnostics.Length);
        Assert.All(reader.Diagnostics, d => Assert.Equal("NORMAL.AUDIT_PROBE.PORTFOLIO_READ_DENIED", d));
    }
}
