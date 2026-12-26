using TomasAI.IFM.Application.Backtesting.CaseData;

namespace TomasAI.IFM.Application.Backtesting.Contracts.UnitTests;

public sealed class HarnessPublicationHistoryTests
{
    [Fact]
    public void Initial_snapshot_and_follow_do_not_skip_a_message_published_at_the_boundary()
    {
        var owner = new HarnessRunScope(Guid.NewGuid(), 1, Path.GetTempPath());
        var history = new HarnessPublicationHistory<string>(owner, 4);
        history.Append(owner, Guid.NewGuid(), "Preparing");
        var snapshot = history.Read(owner, 0, 4);
        history.Append(owner, Guid.NewGuid(), "Running");
        var follow = history.Read(owner, snapshot.ThroughSequence, 4);
        Assert.Equal("Preparing", Assert.Single(snapshot.Items).Value);
        Assert.Equal("Running", Assert.Single(follow.Items).Value);
        Assert.False(follow.RetentionGap); Assert.Equal(2, follow.ThroughSequence);
    }

    [Fact]
    public void Duplicate_delivery_is_idempotent_but_conflicting_identity_is_visible()
    {
        var owner = new HarnessRunScope(Guid.NewGuid(), 1, Path.GetTempPath());
        var history = new HarnessPublicationHistory<string>(owner, 2); var id = Guid.NewGuid();
        Assert.Equal(history.Append(owner, id, "Preparing"), history.Append(owner, id, "Preparing"));
        Assert.Throws<InvalidDataException>(() => history.Append(owner, id, "Running"));
        Assert.Single(history.Read(owner, 0, 2).Items);
        Assert.Throws<InvalidOperationException>(() => history.Read(owner with { Generation = 2 }, 0, 2));
    }

    [Fact]
    public void Slow_observers_receive_an_explicit_retention_gap_and_cannot_advance_past_the_owner()
    {
        var owner = new HarnessRunScope(Guid.NewGuid(), 1, Path.GetTempPath());
        var history = new HarnessPublicationHistory<string>(owner, 2);
        for (var i = 0; i < 3; i++) history.Append(owner, Guid.NewGuid(), i.ToString());
        var page = history.Read(owner, 0, 1);
        Assert.True(page.RetentionGap); Assert.True(page.HasMore); Assert.Equal(2, page.EarliestSequence);
        Assert.Throws<InvalidDataException>(() => history.Read(owner, 4, 1));
    }
}
