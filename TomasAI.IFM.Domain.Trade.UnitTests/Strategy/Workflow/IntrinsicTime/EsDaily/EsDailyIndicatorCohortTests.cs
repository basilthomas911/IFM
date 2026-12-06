using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyIndicatorCohortTests
{
    [Fact]
    public void Native_common_cohort_preserves_the_recorded_one_second_publication_boundary_without_accepting_unpublished_values()
    {
        var frame = new EsDailySourceFrame(1, 600_500_000_000, 6000, 1,
            new() { BarEndNs = 300_000_000_000, PublishedNs = 301_000_000_000 });
        Assert.False(EsDailyIndicatorCohort.IsCurrent(frame));
        Assert.True(EsDailyIndicatorCohort.IsCurrent(frame, allowPublicationDelay: true));
        Assert.False(EsDailyIndicatorCohort.IsCurrent(frame with { EventNs = 601_000_000_000 }, allowPublicationDelay: true));
        Assert.True(EsDailyIndicatorCohort.IsCurrent(frame with { Indicators = new() { BarEndNs = 600_000_000_000,
            PublishedNs = 600_400_000_000 } }, allowPublicationDelay: true));
        Assert.False(EsDailyIndicatorCohort.IsCurrent(frame with { Indicators = new() { BarEndNs = 600_000_000_000,
            PublishedNs = 600_600_000_000 } }, allowPublicationDelay: true));
    }
    [Theory]
    [InlineData(299, 0, false)]
    [InlineData(300, 0, false)]
    [InlineData(300, 300, true)]
    [InlineData(599, 300, true)]
    [InlineData(600, 300, false)]
    [InlineData(600, 600, true)]
    [InlineData(599, 600, false)]
    public void Live_source_requires_the_latest_completed_cohort(long seconds, long barSeconds, bool expected)
    {
        var frame = new EsDailySourceFrame(1, seconds * 1_000_000_000, 6000, 1,
            new() { BarEndNs = barSeconds * 1_000_000_000, PublishedNs = barSeconds * 1_000_000_000 });
        Assert.Equal(expected, EsDailyIndicatorCohort.IsCurrent(frame));
        Assert.False(EsDailyIndicatorCohort.IsCurrent(frame with { Indicators = frame.Indicators with { PublishedNs = frame.EventNs + 1 } }));
    }
}
