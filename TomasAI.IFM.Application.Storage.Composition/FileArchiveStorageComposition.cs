using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;
using TomasAI.IFM.Shared.Workloads;
using TomasAI.IFM.Application.MarketData.Storage;
using Microsoft.Extensions.Hosting;

namespace TomasAI.IFM.Application.Storage.Composition;

/// <summary>Explicit candidate opt-in. Registering the normal file store never starts a provider or opens a database.</summary>
public static class FileArchiveStorageComposition
{
    public static StorageWorkloadSelection Configure(IServiceCollection services,IConfiguration config)
    {
        var selection=StorageWorkloadSelection.Parse(config["Storage:RawStore"]);
        if(!selection.UsesNormalFileArchive)return selection;
        if(!TradingWorkloadPolicy.Parse(config[TradingWorkloadPolicy.ConfigurationKey]).IsEsOnly)
            throw new InvalidOperationException("FileArchive raw storage currently requires the explicit EsOnly.v1 workload.");
        // The Development manager can preserve an old ContentRoot for financial owners.
        // Pin one source-selected archive document instead of copying settings over that root.
        var documentPath=config["Storage:FileArchive:ConfigurationPath"];
        if(documentPath is not null&&!Path.IsPathFullyQualified(documentPath))
            throw new InvalidOperationException("Archive configuration documents require an explicit absolute path.");
        var document=documentPath is null?null:new ConfigurationBuilder().AddJsonFile(documentPath,optional:false,reloadOnChange:false).Build();
        using var documentLifetime=document as IDisposable;
        IConfiguration selected=document??config;
        if(document is not null&&(selected["Storage:RawStore"]!="FileArchive"
            ||selected[TradingWorkloadPolicy.ConfigurationKey]!=TradingWorkloadPolicy.EsOnlyProfile))
            throw new InvalidOperationException("The selected archive document must explicitly identify FileArchive and EsOnly.v1.");
        var options=selected.GetSection("Storage:FileArchive").Get<FileArchiveRawStoreOptions>()
            ??throw new InvalidOperationException("Explicit Storage:FileArchive configuration is required.");
        var maximumStartupBatches=selected.GetValue("Storage:FileArchive:MaximumStartupBatches",100_000);
        var minimumFreeBytes=selected.GetValue<long>("Storage:FileArchive:MinimumFreeBytes",0);
        var nativeLibrary=config["Storage:FileArchive:NativeLibraryPath"]??selected["Storage:FileArchive:NativeLibraryPath"]
            ??config["MarketDataHost:Rust:LibraryPath"]??Path.Combine(AppContext.BaseDirectory,"ifm_market_data_native.dll");
        // An authenticated replay host may already have selected no-CQL ownership.
        // Explicit file configuration adds the normal file owner while its read port still receives the replay cutoff.
        services.RemoveAll<StorageWorkloadSelection>();
        services.AddSingleton(selection);
        services.TryAddSingleton(options);
        services.TryAddSingleton<NativeMarketDataRuntime>(_=>new NativeMarketDataRuntime(Path.GetFullPath(nativeLibrary)));
        services.TryAddSingleton<FileArchiveRawStore>();
        services.TryAddSingleton(_=>new RawFuturesFileBatchStore(Path.Combine(options.RootDirectory,"raw-batches"),
            maximumStartupBatches,minimumFreeBytes));
        services.AddHostedService<FileArchiveStorageStartup>();
        return selection;
    }
}

/// <summary>Once-per-host preparation before consumers run; never reinitializes or scans on a strategy query.</summary>
public sealed class FileArchiveStorageStartup(FileArchiveRawStore store,RawFuturesFileBatchStore batches):IHostedService
{
    public async Task StartAsync(CancellationToken token)
    {
        await store.PrepareAsync(token).ConfigureAwait(false);
        await foreach(var batch in batches.ReadAllAsync(token).ConfigureAwait(false))store.AppendBatch(batch);
    }
    public Task StopAsync(CancellationToken token)=>Task.CompletedTask;
}
