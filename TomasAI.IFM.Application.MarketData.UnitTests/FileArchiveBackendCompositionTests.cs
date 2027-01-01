using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Application.MarketData.Host;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.Workloads;

namespace TomasAI.IFM.Application.MarketData.UnitTests;

public sealed class FileArchiveBackendCompositionTests
{
    static IConfiguration Config(string profile = TradingWorkloadPolicy.EsOnlyProfile) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:RawStore"] = "FileArchive", [TradingWorkloadPolicy.ConfigurationKey] = profile,
            ["Storage:FileArchive:RootDirectory"] = Path.Combine(Path.GetTempPath(), "ifm-sf05-not-started"),
            // Deliberately unreachable: resolving connection settings is metadata-only, never a database probe.
            ["Storage:PostgresConnection"] = "Host=127.0.0.1;Port=1;Database=sf05_composition;Username=sf05",
            ["MarketDataHost:DataSource"] = "DatabentoLive"
        }).Build();

    [Fact]
    public void Normal_backend_file_mode_has_no_raw_connection_or_Scylla_repository_registration()
    {
        var services = new ServiceCollection(); services.AddLogging();
        services.AddMarketDataBackend(Config());
        using var provider = services.BuildServiceProvider();
        Assert.Null(provider.GetRequiredService<IDbConnectionSettings>()["TradeTickQuoteDbConnection"]);
        Assert.Equal("System.Data.Postgres", provider.GetRequiredService<IDbConnectionSettings>()["MarketDataDbConnection"].ProviderName);
        Assert.False(provider.GetRequiredService<StorageWorkloadSelection>().RequiresScylla);
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(TradeTickQuoteDbContext));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IHostedService)
            && descriptor.ImplementationType == typeof(FileArchiveStorageStartup));
    }

    [Fact]
    public void File_mode_rejects_unqualified_options_workload_before_starting_any_host()
    {
        var services = new ServiceCollection();
        Assert.Throws<InvalidOperationException>(() => services.AddMarketDataBackend(Config(TradingWorkloadPolicy.FullProfile)));
    }

    [Fact]
    public void Source_selected_document_overrides_preserved_content_root_archive_settings()
    {
        var directory=Path.Combine(Path.GetTempPath(),"ifm-sf06-config-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var file=Path.Combine(directory,"archive-config.json");
            var selectedRoot=Path.Combine(directory,"selected-archives");
            File.WriteAllText(file,System.Text.Json.JsonSerializer.Serialize(new
            {
                TradingWorkload=new{Profile=TradingWorkloadPolicy.EsOnlyProfile},
                Storage=new{RawStore="FileArchive",FileArchive=new{RootDirectory=selectedRoot,MaximumPreparedRecords=12345}}
            }));
            var config=new ConfigurationBuilder().AddConfiguration(Config()).AddInMemoryCollection(new Dictionary<string,string?>
            { ["Storage:FileArchive:ConfigurationPath"]=file }).Build();
            var services=new ServiceCollection();
            FileArchiveStorageComposition.Configure(services,config);
            using var provider=services.BuildServiceProvider();
            var options=provider.GetRequiredService<FileArchiveRawStoreOptions>();
            Assert.Equal(selectedRoot,options.RootDirectory);
            Assert.Equal(12345,options.MaximumPreparedRecords);
        }
        finally{Directory.Delete(directory,true);}
    }

    [Fact]
    public void Wrong_storage_document_or_relative_selection_is_rejected_before_host_start()
    {
        var file=Path.Combine(Path.GetTempPath(),"ifm-sf06-wrong-"+Guid.NewGuid().ToString("N")+".json");
        File.WriteAllText(file,"{\"Storage\":{\"RawStore\":\"Scylla\"}}");
        try
        {
            foreach(var path in new[]{file,"relative-archive-config.json"})
            {
                var config=new ConfigurationBuilder().AddConfiguration(Config()).AddInMemoryCollection(new Dictionary<string,string?>
                { ["Storage:FileArchive:ConfigurationPath"]=path }).Build();
                Assert.Throws<InvalidOperationException>(()=>FileArchiveStorageComposition.Configure(new ServiceCollection(),config));
            }
        }
        finally{File.Delete(file);}
    }
}
