using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplaySubscriptionReconciliationTests
{
    readonly IDurableSubscriptionIntentStore intent = Substitute.For<IDurableSubscriptionIntentStore>();
    readonly ICommittedBusinessEventJournal journal = Substitute.For<ICommittedBusinessEventJournal>();
    static readonly string[] Sources = ["IntrinsicTimeWorkflow:11111111111111111111111111111111", "TradeOrder:101.701.1.22222222222222222222222222222222", "TradePosition:101.701.1.1.33333333333333333333333333333333"];

    public ReplaySubscriptionReconciliationTests()
    {
        journal.ReadPendingHandoffsAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<EventLogReadModel>());
        journal.ReadPendingAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<EventLogReadModel>());
        journal.ReadIssuesAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<CommittedBusinessProjectionIssue>());
        intent.ReadPendingOutboxAsync("IFM", "GLBX.MDP3", 1000, Arg.Any<CancellationToken>()).Returns(Array.Empty<DurableSubscriptionOutboxItem>());
        intent.ReadCompactionProofsAsync("IFM", "GLBX.MDP3", Arg.Any<long>(), Arg.Any<IReadOnlyList<DurableCompactionRequest>>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<DurableCompactionProof>());
        Set(Sources.Select(Source).ToArray());
    }
    static DurableAuthorityState Source(string source)
    {
        var split = source.IndexOf(':');
        return new(source, 4, Guid.NewGuid(), new string('a',64), new(source[..split], source[(split+1)..], "SelectedContracts"), DurableAuthorityStatus.Terminal, "Closed", []);
    }
    void Set(params DurableAuthorityState[] rows) => intent.ReadAsync("IFM", "GLBX.MDP3", Arg.Any<CancellationToken>()).Returns(new DurableSubscriptionSnapshot(1, "IFM", "GLBX.MDP3", 12, rows));
    Task<ReplaySubscriptionReconciliationEvidence> Read(string[]? expected = null, int trades = 1) => new ReplaySubscriptionReconciliation(intent, journal, ["OriginalBusinessEvent"]).CaptureAsync(expected ?? Sources, trades, true, CancellationToken.None);

    [Fact]
    public async Task ReleasedBusinessSourcesPreserveResidentBaselineAndNeverAcknowledgeOrRepair()
    {
        Set([.. Sources.Select(Source), new("Resident:ES", 1, Guid.NewGuid(), new string('b',64), new("Resident", "ES", "Baseline"), DurableAuthorityStatus.Active, "Resident", [])]);
        var result = await Read();
        Assert.True(result.Summary.Reconciled); Assert.Equal(3, result.Summary.ObservedBusinessAuthorities);
        Assert.Equal(4, result.Snapshot.Authorities.Count);
        await intent.DidNotReceive().AcknowledgeOutboxAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await journal.DidNotReceive().CompleteHandoffAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task EmptyDefaultStoreCannotProveReleaseOfAnActualTrade()
    {
        Set([]); var result = await Read(); Assert.False(result.Summary.Reconciled);
        Assert.Contains(result.Summary.Differences, item => item.Contains("missing", StringComparison.Ordinal));
    }
    [Theory]
    [InlineData(DurableAuthorityStatus.Unknown)]
    [InlineData(DurableAuthorityStatus.Active)]
    public async Task UnknownOrNonterminalBusinessAuthorityCannotPass(DurableAuthorityStatus status)
    {
        Set(Sources.Select(Source).Select((row,index) => index == 0 ? row with { Status = status } : row).ToArray());
        Assert.False((await Read()).Summary.Reconciled);
    }
    [Fact]
    public async Task MissingExpectedCoverageCannotPassEvenWhenRowsAreEmptyAndFlat()
    {
        Set([]); Assert.False((await Read([],1)).Summary.Reconciled);
        Assert.True((await Read([],0)).Summary.Reconciled);
    }
    [Fact]
    public async Task PendingOutboxCannotBeAcknowledgedAwayByFinalReader()
    {
        intent.ReadPendingOutboxAsync("IFM", "GLBX.MDP3", 1000, Arg.Any<CancellationToken>()).Returns(new[]{new DurableSubscriptionOutboxItem(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),12,Sources[0],4,DurableAuthorityStatus.Terminal,"Closed",DateTimeOffset.UnixEpoch)});
        var result = await Read(); Assert.False(result.Summary.Reconciled); Assert.Equal(1,result.Summary.PendingOutbox);
        await intent.DidNotReceive().AcknowledgeOutboxAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task ChangedSnapshotDuringCaptureFailsClosed()
    {
        var first = new DurableSubscriptionSnapshot(1,"IFM","GLBX.MDP3",1,Sources.Select(Source).ToArray());
        intent.ReadAsync("IFM","GLBX.MDP3",Arg.Any<CancellationToken>()).Returns(first, first with {Revision=2});
        Assert.False((await Read()).Summary.Reconciled);
    }

    [Fact]
    public async Task NormalTerminalCompactionRequiresExactOwningProofForEveryMissingSource()
    {
        Set([]);
        intent.ReadCompactionProofsAsync("IFM","GLBX.MDP3",12,Arg.Any<IReadOnlyList<DurableCompactionRequest>>(),Arg.Any<CancellationToken>())
            .Returns(Sources.Select(id => new DurableCompactionProof(id,7,Guid.NewGuid(),new string('a',64))).ToArray());
        var result=await Read(); Assert.True(result.Summary.Reconciled);
        Assert.Equal(3,result.Summary.ObservedBusinessAuthorities); Assert.Equal(3,result.TerminalCompactionProofs.Count);
        Assert.Empty(result.Snapshot.Authorities);
    }
    [Fact]
    public async Task ForeignCompactionProofCannotReplaceExpectedBusinessOwner()
    {
        Set([]);
        intent.ReadCompactionProofsAsync("IFM","GLBX.MDP3",12,Arg.Any<IReadOnlyList<DurableCompactionRequest>>(),Arg.Any<CancellationToken>())
            .Returns(new[]{new DurableCompactionProof("TradePosition:foreign",7,Guid.NewGuid(),new string('a',64))});
        Assert.False((await Read()).Summary.Reconciled);
    }

    [Fact]
    public async Task TerminalAuthoritiesAndZeroPendingCannotHideARejectedSourceReceipt()
    {
        journal.ReadIssuesAsync(Arg.Any<IReadOnlyList<string>>(),Arg.Any<CancellationToken>())
            .Returns(new[]{new CommittedBusinessProjectionIssue(1,4484,1,"OriginalBusinessEvent",Guid.NewGuid(),"InvalidCommittedSource","Immutable source differs.")});
        var result=await Read();Assert.False(result.Summary.Reconciled);
        Assert.Equal(0,result.Summary.PendingProjectionEvents);Assert.Equal(0,result.Summary.PendingHandoffs);
        Assert.Equal(1,result.Summary.RejectedProjectionEvents);Assert.Single(result.RejectedSources);
        await journal.DidNotReceive().RejectAsync(Arg.Any<long>(),Arg.Any<string>(),Arg.Any<string>(),Arg.Any<CancellationToken>());
        await journal.DidNotReceive().AcknowledgeAsync(Arg.Any<long>(),Arg.Any<CancellationToken>());
    }
}
