using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class EsDailyFinancialAuthorityCacheCodecTests
{
    [Fact]
    public void Prepared_financial_version_reuses_typed_record_without_hot_decode()
    {
        var now = new DateTime(2026, 12, 1, 14, 30, 0, DateTimeKind.Utc);
        // Deliberately incomplete scopes: this is a codec/cache fixture, never spending authority.
        var input = new EsDailyCapturedRiskAuthority("Tests", "Tests", "ES", "Tests", "Tests.v1", "SyntheticControlled", false,
            new() { SourceId = EsDailyField<string>.Present("Tests"), SourceVersion = EsDailyField<string>.Present("1"),
                AvailableNs = EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64, "nanoseconds", "Tests", ExactText: "1")) },
            new(1, 1, new(StrategyCatalogKind.Deployment, Guid.NewGuid(), 1), "ES", 0, 0, 0, [], [], now, now.AddSeconds(3), "Emulator"));
        var encoded = EsDailyCapturedRiskAuthorityCodec.Write(input);
        EsDailyCapturedRiskAuthorityCodec.PrepareCached(encoded);
        var before = EsDailyRuntimeHotPathScope.ForbiddenCalls;
        using (EsDailyRuntimeHotPathScope.Enter())
        {
            var first = EsDailyCapturedRiskAuthorityCodec.Read(encoded);
            Assert.Same(first, EsDailyCapturedRiskAuthorityCodec.Read(encoded));
            Assert.False(first.AllScopesCaptured);
        }
        Assert.Equal(before, EsDailyRuntimeHotPathScope.ForbiddenCalls);
    }
}
