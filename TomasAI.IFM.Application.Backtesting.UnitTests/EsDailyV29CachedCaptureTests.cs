using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Backtesting.UnitTests;
/// <summary>Pure revision-coherence checks. Synthetic values authorize no broker or financial effects.</summary>
public sealed class EsDailyV29CachedCaptureTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Capture_reuses_only_matching_revision_and_preserves_known_exposure_when_mismatched(bool matches)
    {
        var request = new EsDailyFinancialPublicationRequest("V29Cache", "isolated", "ES20261218", new(2026, 12, 4));
        var owner = Guid.NewGuid(); var cache = new EsDailyCachedFinancialAuthority(request);
        var authority = new EsDailyCachedFinancialState(EsDailySnapshotFinancialProjection.Missing(request, 100), 7, 3, owner, 100, 200);
        Assert.True(cache.Publish(authority, cache.RefreshGeneration));
        var position = new EsDailyWaveFinancialInput { FinancialRevision = matches ? 7 : 6,
            AdmissionRevision = 5, AdmissionState = EsDailyStrategyAdmissionState.Normal,
            PositionState = EsDailyWavePositionState.Open, ObservedNs = 100, SignedQuantity = 1,
            OpeningOperationId = Guid.NewGuid(), PositionId = "SyntheticTrade" };
        var result = cache.Capture(position, 150, 3, owner, true);
        if (matches)
        {
            Assert.Same(authority.Publication, result.AuthorityPublication);
            Assert.Same(position, result.PositionInput);
            Assert.Equal(7, result.PositionInput.FinancialRevision);
            Assert.Equal(100, result.AuthorityPublication.AvailableNs);
        }
        else
        {
            Assert.NotSame(authority.Publication, result.AuthorityPublication);
            Assert.Equal(EsDailyWavePositionState.UnavailableUnresolved, result.PositionInput.PositionState);
            Assert.Equal("CachedFinancialRevisionMismatch", result.PositionInput.Reason);
            Assert.Equal(6, result.PositionInput.FinancialRevision);
            Assert.Equal(position.SignedQuantity, result.PositionInput.SignedQuantity);
            Assert.Equal(position.OpeningOperationId, result.PositionInput.OpeningOperationId);
        }
        Assert.Equal(EsDailyWavePositionState.Open, position.PositionState);
        Assert.Same(authority, cache.Current);
    }
}
