using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayUniverseEpochTests
{
    static (ReplayUniverseEpoch Owner, IReplayMarketEpoch Es, IReplayMarketEpoch Vx) Create()
    {
        var id = Guid.NewGuid(); var es = Substitute.For<IReplayMarketEpoch>(); var vx = Substitute.For<IReplayMarketEpoch>();
        es.Generation.Returns(id); vx.Generation.Returns(id);
        return (new(id, [new(1, new("ES20261218",42,1,MarketDataLane.FuturesGlbx),es),
            new(2, new("VX20261118",42,2,MarketDataLane.FuturesXcbf),vx)]),es,vx);
    }
    [Fact]
    public void Pending_frame_blocks_every_clock_and_only_its_consuming_child_can_acknowledge()
    {
        var (owner,es,vx)=Create(); using(owner)
        {
            owner.Apply(new(){Sequence=1,Source=2,Instrument=42,Publisher=2});
            Assert.Throws<InvalidOperationException>(()=>owner.AdvanceClock(DateTimeOffset.UtcNow));
            Assert.Throws<InvalidOperationException>(()=>owner.Acknowledge(2));
            es.DidNotReceive().Acknowledge(Arg.Any<ulong>()); vx.DidNotReceive().Acknowledge(Arg.Any<ulong>());
            owner.Acknowledge(1); vx.Received(1).Acknowledge(1);
            owner.Apply(new(){Sequence=2,Source=1,Instrument=42,Publisher=1});owner.Acknowledge(2);
            es.Received(1).Acknowledge(1);
        }
    }
    [Fact]
    public void Partially_advanced_native_clock_fences_the_entire_universe()
    {
        var (owner,es,vx)=Create(); using(owner)
        {
            vx.When(child=>child.AdvanceClock(Arg.Any<DateTimeOffset>())).Do(_=>throw new IOException("native clock unavailable"));
            Assert.Throws<IOException>(()=>owner.AdvanceClock(DateTimeOffset.UtcNow));
            Assert.Throws<InvalidOperationException>(()=>owner.AdvanceClock(DateTimeOffset.UtcNow));
            Assert.Throws<InvalidDataException>(()=>owner.Apply(new(){Sequence=1,Source=1,Instrument=42,Publisher=1}));
            owner.StopAdmission(); es.Received().StopAdmission();vx.Received().StopAdmission();
        }
    }
    [Fact]
    public void Stop_and_dispose_visit_all_children_even_if_one_child_fails()
    {
        var (owner,es,vx)=Create();
        es.When(child=>child.StopAdmission()).Do(_=>throw new IOException("stop failed"));
        Assert.Throws<AggregateException>(()=>owner.StopAdmission());vx.Received().StopAdmission();
        Assert.Throws<InvalidOperationException>(()=>owner.AdvanceClock(DateTimeOffset.UtcNow));
        es.When(child=>child.Dispose()).Do(_=>throw new IOException("join failed"));
        Assert.Throws<AggregateException>(()=>owner.Dispose());vx.Received().Dispose();owner.Dispose();
    }
}
