using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
namespace TomasAI.IFM.Application.Backtesting.CaseCoverage.UnitTests;
public sealed class NormalIndicatorSourceProofTests
{
    sealed class SourceFact:FactAttribute{public SourceFact(){if(Environment.GetEnvironmentVariable("IFM_TEST_NORMAL_SOURCE_DATASET") is not{Length:>0})Skip="Requires explicitly pinned ordinary source inputs; starts no application/financial lifecycle.";}}
    [SourceFact]
    public async Task Original_source_produces_warm_causal_Bull_EMA_alignment_and_ATR_at_declared_signal_cut()
    {
        var source=JsonSerializer.Deserialize<ReplayEsDataset>(File.ReadAllBytes(Environment.GetEnvironmentVariable("IFM_TEST_NORMAL_SOURCE_DATASET")!))!;
        var clock=new ReplayTimeProvider(source.BusinessStartUtc,new(Guid.NewGuid(),1));var archives=new List<ReplayWarmupBarArchive>();
        foreach(var input in new[]{source.Warmup}.Concat(source.AdditionalWarmup!.Select(row=>row.Prepared)))archives.Add(await ReplayWarmupBarArchive.OpenAsync(input,clock,default));
        var merged=ReplayWarmupBarArchive.Merge(archives,clock);var seeds=merged.ReadSeed(source.Contract,TimeFrameType.FiveMinutes,300,true,new CmeFuturesMarketSessionCalendar(),DateTimeOffset.Parse("2026-11-04T14:25:00Z"));
        var decoder=Environment.GetEnvironmentVariable("IFM_TEST_OFFLINE_SOURCE_DECODER")!;var archive=source.MarketArchives.Single();
        Assert.Equal(archive.Sha256,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(archive.Path))));
        var start=new ProcessStartInfo(decoder){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};start.ArgumentList.Add(archive.Path);start.ArgumentList.Add("DBN.Mbp10.v3");
        using var process=Process.Start(start)!;var output=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();await process.WaitForExitAsync();Assert.True(process.ExitCode==0,await errors);
        var facts=JsonNode.Parse(await output)!.AsObject();var proof=NormalIndicatorSourceProbe.Calculate(seeds,facts["tradeMinuteBars"]!.AsArray(),DateTimeOffset.Parse("2026-11-04T14:32:00Z"),source.ProviderSymbol,source.Instrument,source.Publisher);
        proof["originalMarketSha256"]=archive.Sha256;proof["originalMinuteSha256"]=source.OriginalWarmup.Sha256;proof["sourceSecondSha256"]=source.AdditionalWarmup.Single(row=>row.Prepared.OriginalBarSeconds==1).Original.Sha256;
        var target=Environment.GetEnvironmentVariable("IFM_TEST_INDICATOR_PROOF_OUTPUT");if(target is not null)await File.WriteAllTextAsync(target,proof.ToJsonString(new JsonSerializerOptions{WriteIndented=true}));
        Assert.True(proof["ema20"]!.GetValue<decimal>()>proof["ema50"]!.GetValue<decimal>()&&proof["ema50"]!.GetValue<decimal>()>proof["ema200"]!.GetValue<decimal>());
        Assert.InRange(proof["atr14"]!.GetValue<decimal>(),0.00000001m,10m);Assert.Equal("2026-11-04T14:30:00.0000000+00:00",proof["lastIntervalEndUtc"]!.GetValue<string>());
        var gap=(JsonArray)facts["tradeMinuteBars"]!.DeepClone();var missing=gap.Single(row=>row!["eventNs"]!.GetValue<long>()==1793802300000000000L);gap.Remove(missing);
        Assert.Throws<InvalidDataException>(()=>NormalIndicatorSourceProbe.Calculate(seeds,gap,DateTimeOffset.Parse("2026-11-04T14:32:00Z"),source.ProviderSymbol,source.Instrument,source.Publisher));
    }
    [SourceFact]
    public async Task Prepared_OHLCV_records_must_equal_actual_SDK_original_range_not_just_repeat_its_hash_header()
    {
        var source=JsonSerializer.Deserialize<ReplayEsDataset>(File.ReadAllBytes(Environment.GetEnvironmentVariable("IFM_TEST_NORMAL_SOURCE_DATASET")!))!;var original=source.OriginalWarmup;var view=source.Warmup;
        var decoder=Environment.GetEnvironmentVariable("IFM_TEST_OFFLINE_SOURCE_DECODER")!;var start=new ProcessStartInfo(decoder){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
        start.ArgumentList.Add(original.Path);start.ArgumentList.Add("DBN.Ohlcv1m.v3");start.ArgumentList.Add(((view.CoverageStartUtc.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100).ToString(System.Globalization.CultureInfo.InvariantCulture));start.ArgumentList.Add(((view.CoverageExclusiveEndUtc.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100).ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var process=Process.Start(start)!;var output=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();await process.WaitForExitAsync();Assert.True(process.ExitCode==0,await errors);
        var facts=JsonNode.Parse(await output)!;var bytes=File.ReadAllBytes(view.PreparedPath);var digest=PortableSourceCoverageQualifier.PreparedOhlcvDigest(bytes);
        Assert.Equal(facts["ohlcvRecordDigest"]!.GetValue<string>(),digest.Hash);Assert.Equal(facts["ohlcvDigestRecordCount"]!.GetValue<long>(),digest.Count);
        var lines=System.Text.Encoding.UTF8.GetString(bytes).Split('\n',StringSplitOptions.RemoveEmptyEntries);var wrapper=JsonNode.Parse(lines[0])!;var row=JsonNode.Parse(wrapper["Json"]!.GetValue<string>())!;
        foreach(var field in new[]{"open","high","low","close"})row[field]=(long.Parse(row[field]!.GetValue<string>(),System.Globalization.CultureInfo.InvariantCulture)+250000000).ToString(System.Globalization.CultureInfo.InvariantCulture);
        wrapper["Json"]=row.ToJsonString();lines[0]=wrapper.ToJsonString();var tampered=PortableSourceCoverageQualifier.PreparedOhlcvDigest(System.Text.Encoding.UTF8.GetBytes(string.Join('\n',lines)));
        Assert.NotEqual(digest.Hash,tampered.Hash);Assert.Equal(digest.Count,tampered.Count);Assert.Equal(original.Sha256,wrapper["SourceSha256"]!.GetValue<string>());
    }

    [SourceFact]
    public async Task Actual_original_definition_qualifies_fifty_USD_per_point_and_rejects_inconsistent_tick_amount()
    {
        var source=JsonSerializer.Deserialize<ReplayEsDataset>(File.ReadAllBytes(Environment.GetEnvironmentVariable("IFM_TEST_NORMAL_SOURCE_DATASET")!))!;
        var start=new ProcessStartInfo(Environment.GetEnvironmentVariable("IFM_TEST_OFFLINE_SOURCE_DECODER")!){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};start.ArgumentList.Add(source.OriginalDefinitions.Path);start.ArgumentList.Add("DBN.InstrumentDef.v3");
        using var process=Process.Start(start)!;var output=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();await process.WaitForExitAsync();Assert.True(process.ExitCode==0,await errors);
        var facts=JsonNode.Parse(await output)!;var json=facts["definitions"]![0]!["sourceJson"]!.GetValue<string>();
        var exact=TomasAI.IFM.Shared.MarketData.Definitions.ExactInstrumentDefinition.Parse(source.Definitions.Dataset,json);
        Assert.Equal(50m,TomasAI.IFM.Application.MarketData.Contracts.InstrumentDefinitionSelectionMapper.PricePointMultiplier(exact));Assert.Equal(250000000,exact.Summary.MinimumPriceIncrement);
        var changed=JsonNode.Parse(json)!;changed["min_price_increment_amount"]="125000001";
        Assert.Null(TomasAI.IFM.Application.MarketData.Contracts.InstrumentDefinitionSelectionMapper.PricePointMultiplier(TomasAI.IFM.Shared.MarketData.Definitions.ExactInstrumentDefinition.Parse(source.Definitions.Dataset,changed.ToJsonString())));
    }

}
