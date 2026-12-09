using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.RunHost;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Frozen manifest parsing only. Actual reference/quote/history checks
/// remain in the independently exercised session-plan preflight.</summary>
public sealed class ReplayFrozenSessionSourceTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"ifm-range-input-"+Guid.NewGuid().ToString("N"));
    ReplayLocalFile File(object value)
    {
        Directory.CreateDirectory(root);var path=Path.Combine(root,Guid.NewGuid().ToString("N")+".json");
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value);System.IO.File.WriteAllBytes(path,bytes);
        return new(path,bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
    static ReplayEsDataset Dataset(DateOnly date)=>new(1,null!,null!,null!,null!,null!,[],"ES20261218","ESZ6",42,1,date,
        new(2026,11,3,23,0,0,TimeSpan.Zero),new(2026,11,3,23,5,0,TimeSpan.Zero),new(2026,11,4,22,0,0,TimeSpan.Zero));
    [Fact]
    public async Task ExistingSingleDatasetAndCapitalIndependentRangeRetainOriginalDatesAndHashes()
    {
        var first=File(Dataset(new(2026,11,4)));var second=File(Dataset(new(2026,11,5)));
        var legacy=await ReplayFrozenSessionSource.ReadAsync(first.Path,default);
        Assert.False(legacy.IsRange);Assert.Single(legacy.Sessions);
        var manifest=File(new ReplaySessionSourceManifest(1,ReplayFrozenSessionSource.Kind,[first,second]));
        var range=await ReplayFrozenSessionSource.ReadAsync(manifest.Path,default);
        Assert.True(range.IsRange);Assert.Equal(new DateOnly(2026,11,4),range.First.ValueDate);
        Assert.Equal(new DateOnly(2026,11,5),range.Sessions[1].ValueDate);
        Assert.IsAssignableFrom<System.Collections.ObjectModel.ReadOnlyCollection<ReplayEsDataset>>(range.Sessions);
    }
    [Fact]
    public async Task ReferencedFileTamperingNeverBecomesAParsedSource()
    {
        var first=File(Dataset(new(2026,11,4)));var second=File(Dataset(new(2026,11,5)));
        var manifest=File(new ReplaySessionSourceManifest(1,ReplayFrozenSessionSource.Kind,[first,second]));
        await System.IO.File.AppendAllTextAsync(second.Path," ");
        await Assert.ThrowsAnyAsync<Exception>(()=>ReplayFrozenSessionSource.ReadAsync(manifest.Path,default));
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DuplicateOrReversedDatesAreRejected(bool duplicate)
    {
        var first=File(Dataset(new(2026,11,5)));var second=File(Dataset(duplicate?new(2026,11,5):new(2026,11,4)));
        var manifest=File(new ReplaySessionSourceManifest(1,ReplayFrozenSessionSource.Kind,[first,second]));
        await Assert.ThrowsAsync<InvalidDataException>(()=>ReplayFrozenSessionSource.ReadAsync(manifest.Path,default));
    }
    [Fact]
    public async Task SourceCannotInjectCapitalOrAcceptCancellationAsCoverage()
    {
        var manifest=File(new{Version=1,Kind=ReplayFrozenSessionSource.Kind,Sessions=Array.Empty<ReplayLocalFile>(),InitialCapitalUsd=50000});
        await Assert.ThrowsAsync<JsonException>(()=>ReplayFrozenSessionSource.ReadAsync(manifest.Path,default));
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>ReplayFrozenSessionSource.ReadAsync(manifest.Path,cancel.Token));
    }
    public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
}
