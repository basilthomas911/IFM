using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System.Reflection;
using Microsoft.Extensions.FileProviders;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyArchiveImportReaderTests
{
    [Theory]
    [InlineData("manifest")]
    [InlineData("trades")]
    [InlineData("warmup")]
    [InlineData("scope")]
    [InlineData("future")]
    [InlineData("disabled")]
    [InlineData("live")]
    public async Task Unapproved_changed_or_future_archive_is_rejected_before_calculation(string change)
    {
        var directory=Path.Combine(Path.GetTempPath(),"ifm-esdaily-import-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            var raw=Path.Combine(directory,"trades.csv");var seed=Path.Combine(directory,"warmup.csv");
            await File.WriteAllTextAsync(raw,"original raw file");await File.WriteAllTextAsync(seed,"original seed file");
            string Hash(string path)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
            var date=change=="future"?new DateOnly(2099,6,1):new DateOnly(2026,6,1);
            var path=Path.Combine(directory,"manifest.json");
            await File.WriteAllTextAsync(path,JsonSerializer.Serialize(new { Entries=new[] { new { Key="session",Date=date.ToString("yyyy-MM-dd"),Contract="ES20260618",
                TradesPath=raw,TradesSha256=Hash(raw),WarmupPath=seed,WarmupSha256=Hash(seed) } } }));
            var hash=Hash(path);
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            { ["EsDailyArchiveBootstrap:Enabled"]=change=="disabled"?"false":"true",["EsDailyArchiveBootstrap:ManifestPath"]=path,["EsDailyArchiveBootstrap:ManifestSha256"]=hash }).Build();
            if(change=="manifest")await File.AppendAllTextAsync(path," ");
            if(change=="trades")await File.AppendAllTextAsync(raw,"changed");
            if(change=="warmup")await File.AppendAllTextAsync(seed,"changed");
            var environment=new TestEnvironment();
            var broker=DispatchProxy.Create<ITradeBroker,BrokerProxy>();
            ((BrokerProxy)(object)broker).Environment=change=="live"?BrokerEnvironment.Live:BrokerEnvironment.Emulator;
            var reader=new EsDailyArchiveImportReader(config,environment,broker,new CmeFuturesMarketSessionCalendar(),TimeProvider.System);
            var command=new ImportEsDailyArchiveSessionCommand { ManifestSha256=hash,EntryKey="session",
                EntityId=new(Guid.NewGuid(),date,change=="scope"?"NQ20260618":"ES20260618","RawWithInitialBarCalibration.v1") };
            var error=await Record.ExceptionAsync(()=>reader.ReadAsync(command,default));
            Assert.True(error is InvalidOperationException or InvalidDataException,error?.ToString());
        }
        finally
        {
            if(!Path.GetFullPath(directory).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Unexpected test cleanup path.");
            Directory.Delete(directory,true);
        }
    }
    sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "EsDailyArchiveImportUnitTests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
    public class BrokerProxy : DispatchProxy
    {
        public BrokerEnvironment Environment;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => method?.Name == "get_Environment" ? Environment : throw new NotSupportedException("Archive validation must not use any order/broker method.");
    }
}
