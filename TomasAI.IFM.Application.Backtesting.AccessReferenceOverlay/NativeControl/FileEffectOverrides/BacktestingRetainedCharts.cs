using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

public sealed record BacktestingRetainedChartArchive(Guid RunId,long Generation,string RequestSha256,
    string TargetRegistrySha256,BacktestingWorkerChartArchive Archive);

/// <summary>Immutable control-owned history. Never queries a worker, actor or trading database.</summary>
public static class BacktestingRetainedCharts
{
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    static readonly SemaphoreSlim Readers=new(2,2);
    /// <summary>Revalidates existing control-owned history after legitimate
    /// mutable retirement. Never creates or repairs missing retained evidence.</summary>
    public static async Task RequireRetainedAsync(BacktestingRun run,string directory,BacktestingWorkerChartArchive original,CancellationToken token)
    {
        var saved=await BacktestingControlEvidence.ReadAsync<BacktestingRetainedChartArchive>(Path.Combine(directory,"charts.json"),token);
        var expected=Path.Combine(directory,"charts.zip");
        if(saved.RunId!=run.Id.Value||saved.Generation!=run.Generation||saved.RequestSha256!=run.RequestSha256
            ||saved.TargetRegistrySha256!=run.TargetRegistrySha256||saved.Archive!=original with{Path=expected}
            ||original.Bytes is <=0 or >4L*1024*1024*1024||original.Sha256 is not{Length:64}
            ||!original.Sha256.All(char.IsAsciiHexDigitLower)||original.PointCount<0||original.Revision<0)
            throw new InvalidDataException("BACKTEST.CHARTS.RETAINED_SCOPE_FENCED");
        BacktestingControlEvidence.RequireWithin(saved.Archive.Path,directory);
        await Verify(saved.Archive.Path,saved.Archive,token);
        await RequireArchiveScope(saved.Archive.Path,run,saved.Archive,token);
    }
    public static async Task RetainAsync(BacktestingRun run,string mutable,string directory,BacktestingWorkerChartArchive source,CancellationToken token)
    {
        BacktestingControlEvidence.RequireWithin(source.Path,mutable);
        if(source.Bytes is <=0 or >4L*1024*1024*1024||source.Sha256 is not{Length:64}||!source.Sha256.All(char.IsAsciiHexDigitLower)||source.PointCount<0)
            throw new InvalidDataException("BACKTEST.CHARTS.ARCHIVE_DESCRIPTOR_INVALID");
        Directory.CreateDirectory(directory);var path=Path.Combine(directory,"charts.zip");
        if(!File.Exists(path))
        {
            var temporary=path+"."+Guid.NewGuid().ToString("N")+".pending";
            await using(var input=TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(source.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous))
            await using(var output=TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous))
            {if(input.Length!=source.Bytes)throw new InvalidDataException("BACKTEST.CHARTS.ARCHIVE_CHANGED");await input.CopyToAsync(output,token);await output.FlushAsync(token);}
            await Verify(temporary,source,token);await RequireArchiveScope(temporary,run,source,token);File.Move(temporary,path,false);
        }
        await Verify(path,source,token);
        await RequireArchiveScope(path,run,source,token);
        await BacktestingControlEvidence.WriteOrVerifyAsync(Path.Combine(directory,"charts.json"),JsonSerializer.SerializeToUtf8Bytes(
            new BacktestingRetainedChartArchive(run.Id.Value,run.Generation,run.RequestSha256,run.TargetRegistrySha256,source with{Path=path})),token);
    }
    static async Task Verify(string path,BacktestingWorkerChartArchive descriptor,CancellationToken token)
    {await using var file=File.OpenRead(path);if(file.Length!=descriptor.Bytes||Convert.ToHexStringLower(await SHA256.HashDataAsync(file,token))!=descriptor.Sha256)throw new InvalidDataException("BACKTEST.CHARTS.ARCHIVE_CHANGED");}

    static async Task RequireArchiveScope(string path,BacktestingRun run,BacktestingWorkerChartArchive descriptor,CancellationToken token)
    {
        await using var file=File.OpenRead(path);using var zip=new ZipArchive(file,ZipArchiveMode.Read,true);
        var manifest=await Entry(zip,"manifest.json",token);var sessions=manifest["sessions"]?.AsArray();
        if(manifest["version"]?.GetValue<int>()!=1||manifest["runId"]?.GetValue<Guid>()!=run.Id.Value
            ||manifest["generation"]?.GetValue<long>()!=run.Generation||manifest["complete"]?.GetValue<bool>()!=true
            ||manifest["pointCount"]?.GetValue<long>()!=descriptor.PointCount||manifest["revision"]?.GetValue<long>()!=descriptor.Revision
            ||descriptor.Revision<0||manifest["epoch"]?.GetValue<Guid>() is not { } epoch||epoch==Guid.Empty
            ||sessions is null||sessions.Count is <1 or >2048
            ||sessions.Any(row=>row?["runId"]?.GetValue<Guid>()!=run.Id.Value||row["generation"]?.GetValue<long>()!=run.Generation))
            throw new InvalidDataException("BACKTEST.CHARTS.ARCHIVE_SCOPE_FENCED");
    }

    public static async Task<JsonElement?> ReadAsync(BacktestingRun run,string directory,DateOnly? requestedDate,string? after,int limit,CancellationToken token)
    {
        if(limit is <1 or >2048)throw new ArgumentException("Invalid chart page bound.");
        var receipt=Path.Combine(directory,"charts.json");if(!File.Exists(receipt))return null;
        var saved=await BacktestingControlEvidence.ReadAsync<BacktestingRetainedChartArchive>(receipt,token);
        if(saved.RunId!=run.Id.Value||saved.Generation!=run.Generation||saved.RequestSha256!=run.RequestSha256||saved.TargetRegistrySha256!=run.TargetRegistrySha256
            ||saved.Archive.Path!=Path.Combine(directory,"charts.zip"))throw new InvalidDataException("BACKTEST.CHARTS.RETAINED_SCOPE_FENCED");
        await Readers.WaitAsync(token);
        try
        {
            await using var file=TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(saved.Archive.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);
            if(file.Length!=saved.Archive.Bytes)throw new InvalidDataException("BACKTEST.CHARTS.ARCHIVE_CHANGED");
            using var zip=new ZipArchive(file,ZipArchiveMode.Read,true);
            var manifest=await Entry(zip,"manifest.json",token);
            if(manifest["runId"]!.GetValue<Guid>()!=run.Id.Value||manifest["generation"]!.GetValue<long>()!=run.Generation||!manifest["complete"]!.GetValue<bool>())
                throw new InvalidDataException("BACKTEST.CHARTS.ARCHIVE_SCOPE_FENCED");
            var dates=manifest["sessions"]!.AsArray().Select(value=>DateOnly.ParseExact(value!["valueDate"]!.GetValue<string>(),"yyyy-MM-dd",CultureInfo.InvariantCulture)).Order().ToArray();
            if(dates.Length is <1 or >2048)throw new InvalidDataException("BACKTEST.CHARTS.DATE_BOUND");
            var date=requestedDate??dates[^1];if(!dates.Contains(date))return null;
            var day=date.ToString("yyyyMMdd",CultureInfo.InvariantCulture);var snapshot=await Entry(zip,day+"/snapshot.json",token);
            var epoch=manifest["epoch"]!.GetValue<Guid>();long offset=0;
            if(after is not null)
            {
                var cursor=BacktestingChartHistoryCursor.Decode(after);
                if(cursor.RunId!=run.Id.Value||cursor.Generation!=run.Generation||cursor.Epoch!=epoch||cursor.Date!=date)
                    throw new ArgumentException("Chart cursor is fenced.");
                offset=cursor.Offset;
            }
            var index=(await Entry(zip,day+"/index.json",token)).AsArray();var total=index.Sum(row=>row!["count"]!.GetValue<long>());
            if(offset<0||offset>total)throw new ArgumentException("Chart cursor offset is invalid.");List<JsonNode> points=[];
            foreach(var item in index)
            {
                var start=item!["start"]!.GetValue<long>();var count=item["count"]!.GetValue<int>();if(start+count<=offset||points.Count==limit)continue;
                var name=item["file"]!.GetValue<string>();if(name!=Path.GetFileName(name))throw new InvalidDataException("BACKTEST.CHARTS.ARCHIVE_ENTRY_FENCED");
                var rows=(await Entry(zip,day+"/"+name,token,16*1024*1024)).AsArray();if(rows.Count!=count)throw new InvalidDataException("BACKTEST.CHARTS.ARCHIVE_PAGE_CHANGED");
                points.AddRange(rows.Skip((int)Math.Max(0,offset-start)).Take(limit-points.Count).Select(row=>row!.DeepClone()));
            }
            var charts=new JsonObject();
            foreach(var group in points.GroupBy(row=>row["chart"]!.GetValue<string>()))
            {
                var rows=group.ToArray();double At(JsonNode row)=>DateTimeOffset.Parse(row["sourceUtc"]!.GetValue<string>(),CultureInfo.InvariantCulture).ToUnixTimeMilliseconds()/1000d;
                var series=new JsonArray();foreach(var values in rows.GroupBy(row=>(Name:row["series"]!.GetValue<string>(),Color:row["color"]!.GetValue<string>())))
                    series.Add(JsonSerializer.SerializeToNode(new{name=values.Key.Name,color=values.Key.Color,points=values.OrderBy(At).Select(row=>new[]{At(row),row["value"]!.GetValue<double>()}).ToArray()},Json));
                charts[group.Key]=JsonSerializer.SerializeToNode(new{status="Committed projection history",start=rows.Min(At),end=rows.Max(At),minimum=rows.Min(row=>row["value"]!.GetValue<double>()),maximum=rows.Max(row=>row["value"]!.GetValue<double>())},Json);
                charts[group.Key]!["series"]=series;
            }
            snapshot["charts"]=charts;snapshot["history"]!["nextCursor"]=Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new{runId=run.Id.Value,generation=run.Generation,epoch,date=date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),offset=offset+points.Count},Json));
            snapshot["history"]!["hasMore"]=offset+points.Count<total;
            return JsonSerializer.SerializeToElement(snapshot,Json);
        }
        finally{Readers.Release();}
    }
    static async Task<JsonNode> Entry(ZipArchive zip,string name,CancellationToken token,int maximum=4*1024*1024)
    {var entry=zip.GetEntry(name)??throw new InvalidDataException("BACKTEST.CHARTS.ARCHIVE_ENTRY_MISSING");if(entry.Length>maximum)throw new InvalidDataException("BACKTEST.CHARTS.ARCHIVE_ENTRY_BOUND");await using var input=entry.Open();return await JsonNode.ParseAsync(input,cancellationToken:token)??throw new InvalidDataException("BACKTEST.CHARTS.ARCHIVE_ENTRY_INVALID");}
}
