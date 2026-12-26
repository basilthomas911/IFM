using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayVxMarketHistoryTests
{
    [Theory]
    [InlineData(false,false,false,true)]
    [InlineData(true,false,false,false)]
    [InlineData(false,true,false,false)]
    [InlineData(false,false,true,false)]
    public void Frozen_vx_recording_requires_hash_positive_prices_and_strict_causal_order(bool corrupt,bool reversed,bool negative,bool passes)
    {
        var path=Path.GetTempFileName();
        try {
            var at=new DateTime(2026,11,4,14,30,0,DateTimeKind.Utc);var date=DateOnly.FromDateTime(at);
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new ReplayVxRecording(1,"SyntheticControlled","VX20261118",date,18.3m,
                [new(at,negative?-1m:18.25m),new(at.AddMinutes(reversed?-1:1),18.2m)]));File.WriteAllBytes(path,bytes);
            var file=new ReplayLocalFile(path,bytes.LongLength,corrupt?new string('0',64):Convert.ToHexStringLower(SHA256.HashData(bytes)));
            if(passes)Assert.Equal(18.25m,ReplayVxMarketHistory.Load(file,date).Points[0].Price);
            else Assert.Throws<InvalidDataException>(()=>ReplayVxMarketHistory.Load(file,date));
        } finally {File.Delete(path);}
    }

    [Fact]
    public void Outlook_http_wire_preserves_nested_decimal_text_for_native_shell()
    {
        var value=new TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels.MarketOutlookReadModel {
            VixFuturesPrice=18.25m,FuturesEodData=new(){ClosePrice=6001.25m} };
        var json=BacktestingMarketOutlookWire.Serialize(value);
        Assert.Equal("18.25",json.GetProperty("vixFuturesPrice").GetString());
        Assert.Equal("6001.25",json.GetProperty("futuresEodData").GetProperty("closePrice").GetString());
    }
}
