using System.Text;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayCompletionDetailTests
{
    [Fact]
    public void ThousandsOfDistinctFailuresRetainCountsWithoutOverflowingCompletionProtocol()
    {
        var failures = Enumerable.Range(0, 6074).Select(index => $"Source {index} could not be decoded: MessagePackSerializationException.").ToArray();
        var detail = ReplayCompletionDetail.Create(false, [], [], failures);
        Assert.Contains("RequiredProjections=6074", detail, StringComparison.Ordinal);
        Assert.Contains("original audit artifacts", detail, StringComparison.Ordinal);
        Assert.True(Encoding.UTF8.GetByteCount(detail) <= ReplayCompletionDetail.MaximumUtf8Bytes);
        Assert.DoesNotContain("Source 6073 ", detail, StringComparison.Ordinal);
    }
    [Fact]
    public void MultibyteUnboundedExamplesCannotSplitUnicodeOrExceedUtf8Budget()
    {
        var large = string.Concat(Enumerable.Repeat("🌍資料", 10000));
        var detail = ReplayCompletionDetail.Create(false, [large], [large + "other"], [large + "more"]);
        Assert.True(Encoding.UTF8.GetByteCount(detail) <= 4096);
        Assert.Equal(detail, new UTF8Encoding(false, true).GetString(new UTF8Encoding(false, true).GetBytes(detail)));
    }
    [Fact]
    public void SuccessfulSummaryIsBoundedAndDoesNotCopyDiagnosticArrays()
    {
        var detail = ReplayCompletionDetail.Create(true, [], [], []);
        Assert.Contains("reconcile", detail, StringComparison.Ordinal);
        Assert.True(Encoding.UTF8.GetByteCount(detail) < 4096);
    }
}
