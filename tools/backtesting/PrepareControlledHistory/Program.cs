using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;

if(args.Length!=3)throw new ArgumentException("Usage: PrepareControlledHistory <authored-plan.json> <pinned-sdk-compiler.exe> <new-directory>");
var raw=File.ReadAllBytes(args[0]);var plan=JsonSerializer.Deserialize<Plan>(raw,new JsonSerializerOptions{UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true})!;
if(plan.Version!=1||plan.Classification!="SyntheticControlled"||plan.CutUtc.Offset!=TimeSpan.Zero||plan.Series.Length is <1 or >3)throw new InvalidDataException("Explicit controlled source plan required");
var root=Path.GetFullPath(args[2]);if(Directory.Exists(root))throw new IOException("Output directory already exists");Directory.CreateDirectory(root);
var calendar=new CmeFuturesMarketSessionCalendar();var results=new List<object>();var clock=new ReplayTimeProvider(plan.CutUtc,new(Guid.NewGuid(),1));
foreach(var series in plan.Series)
{
    if(series.Dataset is not("GLBX.MDP3" or "XCBF.PITCH")||series.Contract.Length!=10
        ||series.Contract[..2]!=(series.Dataset=="GLBX.MDP3"?"ES":"VX")||!DateOnly.TryParseExact(series.Contract[2..],"yyyyMMdd",out _)
        ||series.Instrument==0||series.Publisher==0||series.TickNanounits<=0||series.BaseNanounits<series.TickNanounits*100)throw new InvalidDataException("Explicit controlled economics required");
    var cut=plan.CutUtc.AddSeconds(-30);var daily=RsiHistoricalSeedWindowModel.Create(TimeFrameType.Daily,300,cut,calendar);
    var end=new DateTimeOffset(plan.CutUtc.UtcTicks-plan.CutUtc.UtcTicks%TimeSpan.TicksPerMinute,TimeSpan.Zero);
    var sources=new List<ReplayWarmupBarSource>();var originals=new List<ReplayLocalFile>();
    foreach(var step in new[]{60,1})
    {
        var start=step==60?daily[0].StartUtc:end.AddHours(-2);
        var file=Path.Combine(root,series.Contract+"-"+step+"s.jsonl");var dbn=Path.ChangeExtension(file,"dbn");long count=0;
        using(var writer=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.Read),new System.Text.UTF8Encoding(false),1024*1024))
        {
            for(var date=DateOnly.FromDateTime(start.UtcDateTime).AddDays(-1);date<=DateOnly.FromDateTime(end.UtcDateTime).AddDays(1);date=date.AddDays(1))
            {
                if(!calendar.IsTradingDate(date))continue;var bounds=RsiHistoricalSeedWindowModel.GetSession(calendar,date);
                for(var at=bounds.StartUtc>start?bounds.StartUtc:start;at.AddSeconds(step)<=bounds.EndUtc&&at.AddSeconds(step)<=end;at=at.AddSeconds(step))
                {
                    var ns=checked((at.UtcTicks-DateTime.UnixEpoch.Ticks)*100);var minuteOrdinal=(at.UtcTicks-DateTime.UnixEpoch.Ticks)/TimeSpan.TicksPerMinute;
                    var phase=minuteOrdinal%120;var wave=(phase<=60?phase:120-phase)-30;
                    var price=checked(series.BaseNanounits+wave*series.TickNanounits);count++;
                    writer.WriteLine($"{{\"hd\":{{\"rtype\":{(step==60?33:32)},\"publisher_id\":{series.Publisher},\"instrument_id\":{series.Instrument},\"ts_event\":{ns}}},\"open\":{price},\"high\":{price+2*series.TickNanounits},\"low\":{price-2*series.TickNanounits},\"close\":{price+series.TickNanounits},\"volume\":{(step==60?6000:100)}}}");
                }
            }
        }
        var psi=new ProcessStartInfo(Path.GetFullPath(args[1])){UseShellExecute=false,CreateNoWindow=true};foreach(var arg in new[]{series.Dataset,file,dbn,step.ToString()})psi.ArgumentList.Add(arg);
        using(var child=Process.Start(psi)!){using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));try{await child.WaitForExitAsync(timeout.Token);}catch{if(!child.HasExited){child.Kill(true);await child.WaitForExitAsync();}throw;}if(child.ExitCode!=0)throw new InvalidDataException("Pinned SDK encoding failed");}
        string Hash(string path){using var stream=File.OpenRead(path);return Convert.ToHexStringLower(SHA256.HashData(stream));}
        var originalHash=Hash(dbn);var prepared=file+".prepared.jsonl";long ordinal=0;
        using(var writer=new StreamWriter(new FileStream(prepared,FileMode.CreateNew,FileAccess.Write,FileShare.Read),new System.Text.UTF8Encoding(false),1024*1024))
            foreach(var line in File.ReadLines(file))writer.WriteLine(JsonSerializer.Serialize(new{Version=1,Dataset=series.Dataset,SourceSha256=originalHash,Ordinal=++ordinal,Json=line}));
        var source=new ReplayWarmupBarSource(series.Dataset,originalHash,prepared,new FileInfo(prepared).Length,Hash(prepared),series.Contract,series.ProviderSymbol,series.Instrument,series.Publisher,start,end,step,series.TickNanounits);
        sources.Add(source);originals.Add(new(dbn,new FileInfo(dbn).Length,source.SourceSha256));
    }
    var archives=new List<ReplayWarmupBarArchive>();foreach(var source in sources)archives.Add(await ReplayWarmupBarArchive.OpenAsync(source,clock,default));
    var merged=ReplayWarmupBarArchive.Merge(archives,clock);var checks=new List<object>();
    foreach(var frame in new[]{TimeFrameType.FifteenSeconds,TimeFrameType.OneMinute,TimeFrameType.FiveMinutes,TimeFrameType.FifteenMinutes,TimeFrameType.OneHour,TimeFrameType.FourHours,TimeFrameType.Daily})
    {
        var count=frame is TimeFrameType.FiveMinutes or TimeFrameType.FourHours or TimeFrameType.Daily?300:48;
        var bars=merged.ReadSeed(series.Contract,frame,count,true,calendar,plan.CutUtc.AddSeconds(-30));
        if(bars.Length!=count||bars.Any(b=>!b.IsComplete||!b.IsValid||b.IntervalEndUtc>plan.CutUtc))throw new InvalidDataException("Ordinary seed qualification failed");
        checks.Add(new{Frame=frame.ToString(),Count=bars.Length,First=bars[0].IntervalStartUtc,Last=bars[^1].IntervalEndUtc});
    }
    results.Add(new{series.Contract,Sources=sources,Originals=originals,Checks=checks});
}
await File.WriteAllBytesAsync(Path.Combine(root,"manifest.json"),JsonSerializer.SerializeToUtf8Bytes(new{Version=1,plan.Classification,plan.CutUtc,PlanSha256=Convert.ToHexStringLower(SHA256.HashData(raw)),Series=results,NormalSeedReadsQualified=true,ApplicationStartupQualified=false,FinancialLifecycleQualified=false},new JsonSerializerOptions{WriteIndented=true}));
record Plan(int Version,string Classification,DateTimeOffset CutUtc,Series[] Series);
record Series(string Dataset,string Contract,string ProviderSymbol,uint Instrument,ushort Publisher,long TickNanounits,long BaseNanounits);
