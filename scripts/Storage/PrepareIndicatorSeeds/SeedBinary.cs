using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;

sealed record SeedPlan(string ContractId,string ProviderSymbol,string Dataset,uint InstrumentId,ushort PublisherId,string OriginalArchivePath,string OriginalArchiveSha256,string BinarySha256,
    DateTimeOffset CoverageStartUtc,DateTimeOffset CoverageExclusiveEndUtc,DateTimeOffset CutoffUtc,int ExpectedRecords,
    DateOnly[] Holidays,Dictionary<string,string> EarlyCloses,TimeFrameType[] Frames,int Count=48)
{
    public void Validate()
    {
        if(Dataset!="GLBX.MDP3"||ContractId.Length!=10||!ContractId.StartsWith("ES",StringComparison.Ordinal)||string.IsNullOrWhiteSpace(ProviderSymbol)||InstrumentId==0||PublisherId==0
            ||OriginalArchiveSha256.Length!=64||OriginalArchiveSha256.Any(c=>!char.IsAsciiHexDigit(c))||BinarySha256.Length!=64||BinarySha256.Any(c=>!char.IsAsciiHexDigit(c))||CoverageStartUtc.Offset!=TimeSpan.Zero||CoverageExclusiveEndUtc.Offset!=TimeSpan.Zero||CutoffUtc.Offset!=TimeSpan.Zero
            ||CoverageStartUtc>=CoverageExclusiveEndUtc||ExpectedRecords is<1 or>1_000_000||Count!=48||Frames.Length==0||Frames.Distinct().Count()!=Frames.Length)
            throw new InvalidDataException("Explicit qualified ES source, cutoff, calendar, bounded rows and 48-bar request required.");
        if(Frames.Any(f=>f is not(TimeFrameType.FiveMinutes or TimeFrameType.FifteenMinutes or TimeFrameType.OneHour or TimeFrameType.FourHours or TimeFrameType.Daily)))throw new InvalidDataException("Minute data cannot create sub-minute or trade-derived inputs.");
    }
}
static class SeedBinary
{
    public static async Task<(SortedDictionary<DateTimeOffset,HistoricalProviderRecord> Minutes,int Rows)> ReadAsync(string path,SeedPlan plan,CancellationToken token)
    {
        await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
        if(!string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(stream,token)),plan.BinarySha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Original minute binary differs from the qualified converter receipt.");
        stream.Position=0;
        var header=new byte[8];await stream.ReadExactlyAsync(header,token);
        if(!header.AsSpan().SequenceEqual("IFMOHL01"u8)||(stream.Length-8)%56!=0||(stream.Length-8)/56!=plan.ExpectedRecords)throw new InvalidDataException("Original minute envelope/count is invalid.");
        SortedDictionary<DateTimeOffset,HistoricalProviderRecord> result=[];var row=new byte[56];var count=0;
        while(stream.Position<stream.Length)
        {
            await stream.ReadExactlyAsync(row,token);count++;
            var instrument=BinaryPrimitives.ReadUInt32LittleEndian(row);var publisher=BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(4));
            var ns=BinaryPrimitives.ReadInt64LittleEndian(row.AsSpan(8));
            var open=BinaryPrimitives.ReadInt64LittleEndian(row.AsSpan(16));var high=BinaryPrimitives.ReadInt64LittleEndian(row.AsSpan(24));
            var low=BinaryPrimitives.ReadInt64LittleEndian(row.AsSpan(32));var close=BinaryPrimitives.ReadInt64LittleEndian(row.AsSpan(40));var volume=BinaryPrimitives.ReadInt64LittleEndian(row.AsSpan(48));
            if(instrument==0||publisher==0||BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(6))!=0||ns<=0||ns%60_000_000_000!=0
                ||low<=0||low>Math.Min(open,close)||high<Math.Max(open,close)||low>high||volume<0||new[]{open,high,low,close}.Any(v=>v%250_000_000!=0))throw new InvalidDataException("Original ES minute identity/economics invalid.");
            var at=DateTimeOffset.UnixEpoch.AddTicks(ns/100);
            if(at<plan.CoverageStartUtc||at>=plan.CoverageExclusiveEndUtc)throw new InvalidDataException("Original minute outside frozen request.");
            if(instrument!=plan.InstrumentId||publisher!=plan.PublisherId)continue;
            var record=new HistoricalProviderRecord{Kind=HistoricalProviderRecordKind.Ohlcv,Symbol=plan.ProviderSymbol,InstrumentId=instrument.ToString(CultureInfo.InvariantCulture),PublisherId=publisher.ToString(CultureInfo.InvariantCulture),
                EventTimestampUtc=at,Open=open/1_000_000_000m,High=high/1_000_000_000m,Low=low/1_000_000_000m,CloseOrPrice=close/1_000_000_000m,VolumeOrSize=volume};
            if(!result.TryAdd(at,record))throw new InvalidDataException("Duplicate selected original minute; no silent deduplication.");
        }
        return(result,count);
    }
}
