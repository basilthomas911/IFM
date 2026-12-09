using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Worker.MarketData;
using TomasAI.IFM.Application.MarketData.Recovery;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayPositionClosingQuoteSourceTests
{
    [Fact]
    public async Task MissingRecordedEvidenceRemainsNoCoverageRatherThanAnEmptyOrProviderResult()
    {
        IPositionClosingQuoteSource source = new ReplayPositionClosingQuoteSource();
        var failure = await Assert.ThrowsAsync<ReplayNoCoverageException>(() => source.AcquireAsync(
            new("ES20261218", 1, "GLBX.MDP3"), new(2026, 11, 4),
            new DateTime(2026, 11, 4, 21, 0, 0, DateTimeKind.Utc), CancellationToken.None));
        Assert.Equal("REPLAY.NO_COVERAGE", failure.Code);
        Assert.Equal("RecordedPositionClosingQuoteRecovery", failure.Operation);
    }

    [Fact]
    public async Task CanceledRecoveryPreservesCancellation()
    {
        IPositionClosingQuoteSource source = new ReplayPositionClosingQuoteSource();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.AcquireAsync(
            new("ES20261218", 1, "GLBX.MDP3"), new(2026, 11, 4),
            new DateTime(2026, 11, 4, 21, 0, 0, DateTimeKind.Utc), cancellation.Token));
    }
}
