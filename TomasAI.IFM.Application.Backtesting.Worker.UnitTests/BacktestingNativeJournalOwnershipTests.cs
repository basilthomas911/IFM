using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Trading.Native;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class BacktestingNativeJournalOwnershipTests
{
 [Fact]public void Only_actual_apply_then_exact_ack_advances_head(){var f=new Fixture();Assert.Throws<InvalidDataException>(()=>f.Epoch.Acknowledge(1));f.Epoch.Apply(f.Input);Assert.Empty(f.Epoch.Acknowledged);Assert.Throws<InvalidDataException>(()=>f.Epoch.Acknowledge(2));Assert.Equal(0,f.Native.Acks);f.Epoch.Acknowledge(1);Assert.Single(f.Epoch.Acknowledged);Assert.False(f.Epoch.HasUnconfirmedFrame);Assert.Throws<InvalidDataException>(()=>f.Epoch.Acknowledge(1));Assert.Equal(1,f.Native.Acks);}
 [Fact]public void Failed_native_ack_retains_source_without_fabricating_receipt(){var f=new Fixture();f.Native.Fail=true;f.Epoch.Apply(f.Input);Assert.Throws<IOException>(()=>f.Epoch.Acknowledge(1));Assert.True(f.Epoch.HasUnconfirmedFrame);Assert.Empty(f.Epoch.Acknowledged);Assert.Equal(0UL,f.Epoch.LastObservedAcknowledgedSequence);Assert.Throws<InvalidOperationException>(()=>f.Epoch.Dispose());Assert.Equal(0,f.Native.Disposals);}
