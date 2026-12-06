using TomasAI.IFM.Application.Storage.TradeDb;
using System.Runtime.CompilerServices;

using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests;

public sealed class StorageOwnershipConventionTests
{
    [Fact]
    public void Storage_root_contains_only_database_directories()
    {
        var folder = Path.Combine(RepositoryRoot(), "TomasAI.IFM.Application.Storage");
        Assert.All(Directory.GetDirectories(folder), path =>
            Assert.EndsWith("Db", Path.GetFileName(path), StringComparison.Ordinal));
        Assert.False(Directory.Exists(Path.Combine(folder, "Diagnostics")));
        Assert.False(Directory.Exists(Path.Combine(folder, "FileSystem")));
        Assert.False(Directory.Exists(Path.Combine(folder, "Docs")));
    }

    [Fact]
    public void Trade_storage_trace_remains_owned_by_its_database_module()
    {
        Assert.Equal("TomasAI.IFM.Application.Storage", typeof(TradeStorageTelemetry).Assembly.GetName().Name);
        Assert.Equal("TomasAI.IFM.Application.Storage.TradeDb", typeof(TradeStorageTelemetry).Namespace);
        Assert.Equal("TomasAI.IFM.Trade.Persistence", TradeStorageTelemetry.Source.Name);
        Assert.True(File.Exists(Path.Combine(RepositoryRoot(), "TomasAI.IFM.Application.Storage", "TradeDb", "TradeDbContextExtensions.cs")));
    }

    static string RepositoryRoot([CallerFilePath] string path = "") => Path.GetDirectoryName(Path.GetDirectoryName(path))!;
}
