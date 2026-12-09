using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayMarketDataOwnershipTests
{
    sealed class Application : ReplayApplicationServicesBase;
    sealed class Host : ReplayHostServicesBase;
    sealed class BoundApplication(TimeProvider clock) : ReplayApplicationServicesBase, IReplayClockBinding
    { public TimeProvider BusinessClock => clock; }
    sealed class BoundHost(TimeProvider clock) : ReplayHostServicesBase, IReplayClockBinding
    { public TimeProvider BusinessClock => clock; }
    static ReplayTimeProvider Clock() => new(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));

    [Fact]
    public void ExistingTypedLiveConstructorRetainsTokioOwnershipAndReplayRequiresExplicitSelection()
    {
        Assert.Equal(MarketDataRecoveryOwnership.TokioDatasetOwner, new RustMarketDataApi(new Application(), new Host()).DatasetRecoveryOwnership);
        var clock = Clock();
        Assert.Throws<ArgumentException>(() => new RustMarketDataApi(new BoundApplication(clock), new BoundHost(clock)));
        var api = new RustMarketDataApi(new BoundApplication(clock), new BoundHost(clock), MarketDataRecoveryOwnership.FileReplay);
        Assert.Equal(MarketDataRecoveryOwnership.FileReplay, api.DatasetRecoveryOwnership);
    }

    [Fact]
    public void FileReplayCannotBindLiveUnboundPhysicalOrForeignClockAdapters()
    {
        var clock = Clock();
        Assert.Throws<ArgumentException>(() => new RustMarketDataApi(new Application(), new Host(), MarketDataRecoveryOwnership.FileReplay));
        Assert.Throws<ArgumentException>(() => new RustMarketDataApi(new BoundApplication(clock), new BoundHost(Clock()), MarketDataRecoveryOwnership.FileReplay));
        Assert.Throws<ArgumentException>(() => new RustMarketDataApi(new BoundApplication(TimeProvider.System), new BoundHost(TimeProvider.System), MarketDataRecoveryOwnership.FileReplay));
        Assert.Throws<ArgumentException>(() => new RustMarketDataApi(new BoundApplication(clock), new Host(), MarketDataRecoveryOwnership.FileReplay));
        Assert.Throws<ArgumentException>(() => new RustMarketDataApi(new Application(), new Host(), MarketDataRecoveryOwnership.Process));
    }
}
