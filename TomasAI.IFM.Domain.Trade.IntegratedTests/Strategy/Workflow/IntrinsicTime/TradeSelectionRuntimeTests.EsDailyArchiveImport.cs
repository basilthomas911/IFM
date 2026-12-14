using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

public sealed partial class TradeSelectionRuntimeTests
{
    sealed class ArchiveTestOperationalReadiness : TomasAI.IFM.Application.Api.Server.Core.Startup.Application.IApplicationOperationalReadiness
    {
        public Task WaitAsync(CancellationToken token) { token.ThrowIfCancellationRequested(); return Task.CompletedTask; }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EsDaily_explicit_archive_import_verifies_files_commits_history_and_retries_without_orders(bool repairExisting)
    {
        // Synthetic files exist only in this disposable regression store, never development history.
        var folder=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"ifm-esdaily-archive-test-"+Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(folder);
        try
        {
            var date=new DateOnly(2026,6,1);var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
            DateTime At(DateOnly day,int hour,int minute=0)=>TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour,minute)),eastern);
            var raw=Path.Combine(folder,"trades.csv");var seed=Path.Combine(folder,"warmup.csv");var manifest=Path.Combine(folder,"manifest.json");
            var start=At(date.AddDays(-1),18);var end=At(date,16);
            using(var writer=new StreamWriter(seed))
            {
                writer.WriteLine("intervalstart,intervalend,openprice,highprice,lowprice,closeprice,firstmarketevent,lastmarketevent");
                for(var i=200;i>0;i--)
                {
                    var at=start.AddHours(-1).AddMinutes(-5*i);
                    writer.WriteLine(FormattableString.Invariant($"{at:O},{at.AddMinutes(5):O},6000,6001,5999,6000,{at:O},{at.AddMinutes(5).AddTicks(-1):O}"));
                }
            }
            var rows=0;
            using(var writer=new StreamWriter(raw))
            {
                writer.WriteLine("event_ns,receive_ns,sequence,price,size,instrument,publisher,flags,action");
                for(var at=start;at<=end;at=at.AddMinutes(5))
                {
                    var ns=EsDailyArchiveReplay.Ns(at.AddSeconds(1));rows++;
                    writer.WriteLine(FormattableString.Invariant($"{ns},{ns},{rows},6000,1,123,1,0,84"));
                }
            }
            string Hash(string file)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
            var id=new EsDailySessionEntityId(Guid.NewGuid(),date,"ES20260618","RawWithInitialBarCalibration.v1");
            await File.WriteAllTextAsync(manifest,JsonSerializer.Serialize(new { Entries=new[] { new { Key="regression",Date="2026-06-01",Contract=id.Contract,
                TradesPath=raw,TradesSha256=Hash(raw),WarmupPath=seed,WarmupSha256=Hash(seed),InstrumentId=123,OriginalRows=rows,
                Eligible=true,EligibilityReason="IsolatedSyntheticRegressionOnly",FlattenMinute=955,
                OriginalArchiveSha256s=new[] { Hash(raw) },OriginalProofSha256=Hash(seed),SourceFormat="IsolatedSyntheticRegressionOnly" } } }));
            var hash=Hash(manifest);
            await using var infra=new TomasAI.IFM.IntegrationTesting.IsolatedIntegrationInfrastructure("esdailyarchive",includeCql:false);
            await infra.StartBrokerOnlyAsync();
            await using var factory=Host(brokerUrl:infra.NatsUrl,actualMarketData:true).WithWebHostBuilder(builder=>
                builder.UseEnvironment("Development").UseSetting("EsDailyArchiveBootstrap:Enabled","true")
                    .UseSetting("EsDailyArchiveBootstrap:ManifestPath",manifest).UseSetting("EsDailyArchiveBootstrap:ManifestSha256",hash)
                    .ConfigureServices(services=>
                    {
                        // This isolated actor/file test owns no external feed or indicator monitor.
                        services.RemoveAll<TomasAI.IFM.Application.Api.Server.Core.Startup.Application.IApplicationOperationalReadiness>();
                        services.AddSingleton<TomasAI.IFM.Application.Api.Server.Core.Startup.Application.IApplicationOperationalReadiness>(new ArchiveTestOperationalReadiness());
                    }));
            _=factory.CreateClient();await IsolatedApplicationStartup.StartAsync(factory.Services);
            using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(2));var token=deadline.Token;
            var actors=factory.Services.GetRequiredService<IActorService>();var source=factory.Services.GetRequiredService<EsDailySourceReadStore>();
            var command=new ImportEsDailyArchiveSessionCommand { CommandId=Guid.NewGuid(),EntityId=id,EntryKey="regression",ManifestSha256=hash,
                Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ImportEsDailyArchiveSessionCommand.Verb,id.Format()) };
            EsDailySessionDefinition? original=null;
            if(repairExisting)
            {
                var definition=new TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesContractV3ReadModel {
                    ContractId=id.Contract,Symbol="ES",Description="Isolated archive repair fixture",LocalSymbol="ESM6",
                    SecurityType="FUT",Currency="USD",Exchange="CME",Multiplier="50",LastTradeDate=new(2026,6,18)};
                var added=await factory.Services.GetRequiredService<TomasAI.IFM.Domain.MarketData.Shared.ServiceApi.IMarketDataCommandApi>()
                    .AddFuturesContractAsync(definition,true).WaitAsync(token);
                Assert.True(added.Success,added.ErrorMessage);
                var activation=new ActivateEsDailySessionCommand {CommandId=Guid.NewGuid(),EntityId=id,
                    Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ActivateEsDailySessionCommand.Verb,id.Format()),
                    Activation=new() {CaptureOnly=true,SourceEpoch=Guid.NewGuid(),History=new(id.HistoryId,0,[],[]),
                        RthOpenUtc=At(date,9,30),FlattenUtc=At(date,15,55),CalendarVersion="ES.Daily.ExchangeCalendar.v1"}};
                var activated=await actors.RequestAsync<ActivateEsDailySessionCommand,EsDailySessionEntityId>(activation,token);
                Assert.True(activated.Success,activated.ErrorMessage);
                while((original=await source.SessionAsync(id,token)) is null)await Task.Delay(50,token);
                var createOnly=await actors.RequestAsync<ImportEsDailyArchiveSessionCommand,EsDailySessionEntityId>(command,token);
                Assert.False(createOnly.Success);
                command=command with {CommandId=Guid.NewGuid(),ExistingSessionRevision=original.Revision};
            }
            var result=await actors.RequestAsync<ImportEsDailyArchiveSessionCommand,EsDailySessionEntityId>(command,token);
            Assert.True(result.Success,result.ErrorMessage);
            while((await source.HistoryAsync(id.HistoryId,token))?.Sessions.Length!=1)await Task.Delay(50,token);
            var session=(await source.SessionAsync(id,token))!;
            Assert.True(session.Completed);Assert.True(session.Activation.CaptureOnly);Assert.NotNull(session.ArchiveImport);
            Assert.Empty(session.Decisions);Assert.Null(session.CapacityDecisionId);
            if(original is not null)
            {
                Assert.Equal(MessagePack.MessagePackSerializer.Serialize(original.Activation),MessagePack.MessagePackSerializer.Serialize(session.Activation));
                Assert.Equal(original.LastOrdinal,session.LastOrdinal);
                Assert.Equal(original.Operations[0],session.Operations[0]);
                Assert.Equal(original.Revision+1,session.Revision);
            }
            var history=(await source.HistoryAsync(id.HistoryId,token))!;
            Assert.Equal(rows,Assert.Single(history.Sessions).SourceOrdinal);Assert.True(history.Sessions[0].CompletionEventLogId>0);
            Assert.True((await actors.RequestAsync<ImportEsDailyArchiveSessionCommand,EsDailySessionEntityId>(command,token)).Success);
            Assert.Equal(session.Revision,(await source.SessionAsync(id,token))!.Revision);
            Assert.Equal(history.Revision,(await source.HistoryAsync(id.HistoryId,token))!.Revision);
            Assert.False((await actors.RequestAsync<ImportEsDailyArchiveSessionCommand,EsDailySessionEntityId>(command with { ManifestSha256=new('f',64) },token)).Success);
            await global::SupervisorTestLifecycle.ShutdownAsync(factory.Services);
        }
        finally
        {
            if(!folder.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Unexpected test cleanup path.");
            Directory.Delete(folder,true);
        }
    }
}
