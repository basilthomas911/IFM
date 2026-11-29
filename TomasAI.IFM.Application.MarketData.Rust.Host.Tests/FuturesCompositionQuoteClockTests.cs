using System.Runtime.InteropServices;
using MessagePack;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using Xunit;

namespace TomasAI.IFM.Application.MarketData.Rust.Host.Tests;

public sealed class FuturesCompositionQuoteClockTests
{
    [Fact]
    public void Native_hot_quote_keeps_local_ingestion_separate_without_changing_durable_source_bytes()
    {
        var at=new DateTimeOffset(2026,11,26,15,0,0,TimeSpan.Zero);
        var memory=Marshal.AllocHGlobal(Marshal.SizeOf<LivePublication>());
        try
        {
            Marshal.Copy(new byte[Marshal.SizeOf<LivePublication>()],0,memory,Marshal.SizeOf<LivePublication>());
            Marshal.WriteInt32(memory,Marshal.OffsetOf<LivePublication>(nameof(LivePublication.Flags)).ToInt32(),3);
            var fields=Marshal.OffsetOf<LivePublication>(nameof(LivePublication.Fields)).ToInt32();
            void Set(int index,long value)=>Marshal.WriteInt64(memory,fields+index*8,value);
            Set(0,20261126);Set(1,42);
            Set(2,(at.AddMilliseconds(1250)-DateTimeOffset.UnixEpoch).Ticks);
            Set(3,(at.AddMilliseconds(1251)-DateTimeOffset.UnixEpoch).Ticks);
            Set(4,(at.AddMilliseconds(-5)-DateTimeOffset.UnixEpoch).Ticks);
            Set(5,1);Set(6,5000L*1_000_000_000);Set(7,10);Set(9,1);Set(10,500025L*10_000_000);Set(11,10);
            var publication=Marshal.PtrToStructure<LivePublication>(memory);
            Assert.True(publication.TryGetMarketPrice("ES20261218",AssetTypeId.Futures,out var price));
            var quote=price.Quote!.Value;
            Assert.Equal(at.AddMilliseconds(1250),quote.EventTimestamp);
            Assert.Equal(at.AddMilliseconds(1251),quote.ReceiveTimestamp);
            Assert.Equal(at.AddMilliseconds(-5),quote.LocalReceivedAtUtc);
            Assert.Equal(MessagePackSerializer.Serialize(quote with { LocalReceivedAtUtc=default }),MessagePackSerializer.Serialize(quote));
            Assert.Equal(default,MessagePackSerializer.Deserialize<TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events.FuturesMarketQuoteSnapshot>(MessagePackSerializer.Serialize(quote)).LocalReceivedAtUtc);
        }
        finally{Marshal.FreeHGlobal(memory);}
    }
}
