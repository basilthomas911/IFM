using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Framework.MarketData.ReferenceData;
using TomasAI.IFM.Shared.MarketData.Contracts.Pricing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

[Collection("Native options component")]
public sealed class ReplayOptionsStartupOwnerTests
{
    sealed class OptionsOwnerTheoryAttribute:TheoryAttribute
    {
        public OptionsOwnerTheoryAttribute()
        {if(new[]{"IFM_TEST_NATIVE_REPLAY_LIBRARY","IFM_TEST_NATS_SERVER","IFM_TEST_OPTIONS_SOURCE_COMPILER"}.Any(name=>string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name))))Skip="Requires isolated native library, controlled DBN data compiler and independently owned component broker.";}
    }
    static ReplayLocalFile FileSource(string path)=>new(Path.GetFullPath(path),new FileInfo(path).Length,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))));

    [OptionsOwnerTheory]
    [InlineData(false,true)][InlineData(true,true)][InlineData(false,false)]
    public async Task Normal_native_options_factory_qualifies_original_file_inputs_on_an_independent_real_broker(bool authenticated,bool includeOptionQuote)
    {
        var root=Path.Combine(Path.GetTempPath(),"ifm-options-startup-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            using var contexts=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures/NativeOptions/contexts.json")));
            var original=contexts.RootElement[0];var at=DateTimeOffset.UnixEpoch.AddTicks(original.GetProperty("at").GetInt64());
            var contract=MessagePackSerializer.Deserialize<OptionPricingConvention>(Convert.FromBase64String(original.GetProperty("contract").GetString()!));
            var clock=new ReplayTimeProvider(at,new(Guid.NewGuid(),1));var date=DateOnly.FromDateTime(at.UtcDateTime);
            var providerTime=checked((ulong)(at.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks-1000)*100);
            const uint underlying=41;
            var instruments=new[]{underlying,contract.InstrumentId}.Order().ToArray();var symbols=instruments.Select(id=>id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var input=Path.Combine(root,"controlled-original-quotes.json");var dbn=Path.Combine(root,"controlled-original-session.dbn");
            object Quote(uint id,long bid,long ask)=>new{instrument=id,publisher=contract.PublisherId,event_ns=providerTime,receive_ns=providerTime,sequence=8,bid,ask,bid_size=10,ask_size=10};
            var quotes=new[]{Quote(underlying,5_999_750_000_000,6_000_000_000_000),Quote(contract.InstrumentId,12_000_000_000,14_000_000_000)};
            File.WriteAllText(input,JsonSerializer.Serialize(new{dataset="GLBX.MDP3",subscription_count=3,quote_replay_completed_after=includeOptionQuote?2:1,quotes=includeOptionQuote?quotes:quotes.Take(1).ToArray()}));
            var compile=new ProcessStartInfo(Environment.GetEnvironmentVariable("IFM_TEST_OPTIONS_SOURCE_COMPILER")!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            compile.ArgumentList.Add(input);compile.ArgumentList.Add(dbn);using(var process=Process.Start(compile)!){var error=process.StandardError.ReadToEndAsync();await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));Assert.Equal(0,process.ExitCode);Assert.Equal("",await error);}
            var xml=Path.Combine(root,"original-treasury.xml");
            File.WriteAllText(xml,$"<feed xmlns='http://www.w3.org/2005/Atom' xmlns:d='http://schemas.microsoft.com/ado/2007/08/dataservices' xmlns:m='http://schemas.microsoft.com/ado/2007/08/dataservices/metadata'><entry><content><m:properties><d:NEW_DATE>{date.AddDays(-1):yyyy-MM-dd}T00:00:00</d:NEW_DATE><d:BC_1MONTH>4.00</d:BC_1MONTH><d:BC_2MONTH>4.10</d:BC_2MONTH><d:BC_3MONTH>4.20</d:BC_3MONTH></m:properties></content></entry></feed>");
            var target=$"/curve.xml?data=daily_treasury_yield_curve&field_tdr_date_value_month={date:yyyyMM}";
            var calendar=new OptionPricingCalendar(contract.CalendarVersion,"America/New_York",date.AddDays(-30),date.AddDays(60),new(18,0),[..Enumerable.Range(-30,91).Select(day=>date.AddDays(day))]);
            var publication=new TreasuryPublicationPolicy("controlled-publications/v1",at.AddDays(-1),at.AddDays(20),[new(date.AddDays(-1),at.AddDays(-1))]);
            var references=new NativeReviewedScopeReferences(calendar,publication,UsTreasuryCurve.ConversionPolicy,[new(contract,underlying,contract.Strike!.Value,true,true)],
                new(){PriceDeltaMilliseconds=10,FullRiskMilliseconds=20},0,false);
            var source=new ReplayInitialDatabentoSession("GLBX.MDP3",
                [$"schema=trades|stype_in=instrument_id|symbols={string.Join(',',symbols)}|snapshot=0|is_last=1|id=1",
                 $"schema=mbp-1|stype_in=instrument_id|symbols={contract.InstrumentId}|snapshot=0|is_last=1|start={checked((at.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100-30_000_000_000)}|id=2",
                 $"schema=mbp-1|stype_in=instrument_id|symbols={underlying}|snapshot=0|is_last=1|id=3"],FileSource(dbn),at,at);
            var package=new ReplayOptionsStartupInput(FileSource(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")!),date,"options"+clock.Identity.RunId.ToString("N"),source,
                [new(target,FileSource(xml),"application/xml",at.AddDays(-1),at.AddDays(1))],"/curve.xml",
                [new(symbols,"trades","instrument_id"),new(symbols,"mbp-1","instrument_id")],
                [new(underlying,contract.UnderlyingContractId,underlying.ToString(),false,null,false,true,contract.PublisherId),new(contract.InstrumentId,contract.ContractId,contract.InstrumentId.ToString(),true,null,false,true,contract.PublisherId)],references,[contract.InstrumentId],[contract.InstrumentId]);
            await using var broker=await OwnedComponentNatsServer.StartAsync(root,authenticated);
            await Assert.ThrowsAsync<InvalidDataException>(()=>ReplayOptionsStartupOwner.StartAsync(package with{Options=[]},clock,
                new(broker.NativeEndpoint,["127.0.0.1:1"]),TimeSpan.FromSeconds(2),default));
            await Assert.ThrowsAsync<InvalidDataException>(()=>ReplayOptionsStartupOwner.StartAsync(package with{Monitored=[]},clock,
                new(broker.NativeEndpoint,["127.0.0.1:1"]),TimeSpan.FromSeconds(2),default));
            if(!includeOptionQuote)
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>ReplayOptionsStartupOwner.StartAsync(package,clock,new(broker.NativeEndpoint,["127.0.0.1:1"]),TimeSpan.FromSeconds(2),default));
                return;
            }
            await using var owner=await ReplayOptionsStartupOwner.StartAsync(package,clock,new(broker.NativeEndpoint,["127.0.0.1:1"]),TimeSpan.FromSeconds(12),default);
            Assert.NotNull(owner.Identity);Assert.Equal(date,owner.Identity.ValueDate);Assert.Equal(0u,owner.Health.MissingProofs);
            var snapshot=owner.ReadSnapshot();var options=Assert.Single(snapshot.Status.Datasets,entry=>entry.Role=="Options");
            Assert.True(options.Healthy);Assert.Equal(owner.Identity.Generation,options.GenerationId);Assert.NotEqual(Guid.Empty,options.WorkerInstanceId);
            await OptionsSnapshotTransportQualification.VerifyAsync(owner,clock,broker,package.Scope);
            Assert.Equal(at,clock.GetUtcNow());Assert.NotEqual(4222,new Uri(broker.Endpoint).Port);
            clock.AdvanceClockTo(at.AddSeconds(1));
            Assert.Throws<ReplayNoCoverageException>(()=>owner.ReadSnapshot());
            // No strategy, broker order, financial lifecycle or application startup is part of this component test.
        }
        finally{Directory.Delete(root,true);}
    }
}
