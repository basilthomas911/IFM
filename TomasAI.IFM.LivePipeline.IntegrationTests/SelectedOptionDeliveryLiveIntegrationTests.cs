using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Workers;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Remote;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Shared.MarketData.Contracts.Ticker;
using Xunit;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class SelectedOptionDeliveryFactAttribute : FactAttribute
{
    public SelectedOptionDeliveryFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("IFM_LIVE_SELECTED_OPTION") != "1")
            Skip = "Explicit opt-in temporary Development market-data subscription; no orders.";
    }
}

[Collection("Live options recovery")]
public sealed class SelectedOptionDeliveryLiveIntegrationTests
{
    [SelectedOptionDeliveryFact]
    public async Task Selected_option_quotes_and_pricing_advance_then_exact_owner_is_released_without_interrupting_futures()
    {
        var directory = Environment.GetEnvironmentVariable("IFM_SELECTED_OPTION_RESULTS")!;
        Assert.False(string.IsNullOrWhiteSpace(directory));
        Directory.CreateDirectory(directory);
        var json = new JsonSerializerOptions { WriteIndented = true };
        void Save(string name, object? value) => File.WriteAllText(Path.Combine(directory, name), JsonSerializer.Serialize(value, json));
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await using var manager = new NatsConnectionManager();
        await using var connection = new MarketDataHostConnection(manager, "nats://127.0.0.1:4222", "development");
        async Task<T> Call<T>(string name, CancellationToken token, params object[] values)
        {
            var method = typeof(IMarketDataApi).GetMethods().Single(m => m.Name == name && m.GetParameters().Length == values.Length + (m.GetParameters().LastOrDefault()?.ParameterType == typeof(CancellationToken) ? 1 : 0));
            var args = values.Select(MarketDataHostConnection.Encode).ToList();
            if (method.GetParameters().LastOrDefault()?.ParameterType == typeof(CancellationToken)) args.Add([]);
            return await connection.PostAsync<T>("api/" + name, new MarketDataApiCall(MarketDataApiClient.Signature(method), args.ToArray()), token);
        }
        var token = timeout.Token;
        var costFile = Environment.GetEnvironmentVariable("IFM_SELECTED_OPTION_COST_PREFLIGHT")!;
        Assert.True(File.Exists(costFile) && File.GetLastWriteTimeUtc(costFile) >= DateTime.UtcNow.AddMinutes(-15), "A fresh zero-cost definition preflight is required.");
        using var cost = JsonDocument.Parse(await File.ReadAllTextAsync(costFile, token));
        Assert.All(cost.RootElement.GetProperty("estimates").EnumerateArray(), row => Assert.Equal(0m, decimal.Parse(row.GetProperty("cost_usd").GetString()!, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture)));

        var before = await Call<MarketDataReadSnapshot>(nameof(IMarketDataApi.GetBackendReadSnapshotAsync), token);
        var initial = Stopwatch.StartNew();
        while (before.NativeOptionWorkload is not { ReplacementPending:false,NativeResourceProofsComplete:true }
            || before.NativeOptionWorkload.OptionScopes.Length==0)
        {
            Save("background-warmup.json",before);
            Assert.True(initial.Elapsed<TimeSpan.FromSeconds(120),"Background scopes did not become fully installed before verification.");
            await Task.Delay(500,token);
            before=await Call<MarketDataReadSnapshot>(nameof(IMarketDataApi.GetBackendReadSnapshotAsync),token);
        }
        Save("before.json", before);
        Assert.True(before.Status.Ready);
        var futures = before.Status.Datasets.Where(d => d.Role == "Futures").ToArray();
        Assert.Equal(2, futures.Length);
        long Counter(MarketDataDatasetStatus d, string name) => d.Counters?.GetValueOrDefault(name) ?? 0;
        var samples = 0;
        async Task CheckFutures(CancellationToken cancellation)
        {
            var current = await Call<MarketDataBackendStatus>(nameof(IMarketDataApi.GetBackendStatusAsync), cancellation);
            Assert.Equal(before.Status.HostInstanceId, current.HostInstanceId);
            foreach (var original in futures)
            {
                var next = Assert.Single(current.Datasets, d => d.Role == "Futures" && d.Dataset == original.Dataset);
                Assert.True(next.Healthy && next.Running); Assert.Null(next.Error);
                Assert.Equal(original.WorkerInstanceId, next.WorkerInstanceId); Assert.Equal(original.GenerationId, next.GenerationId);
                foreach (var name in new[] { "Processing failures", "Provider error events", "Provider session attempts", "Recovery episodes" })
                    Assert.Equal(Counter(original, name), Counter(next, name));
            }
            samples++;
        }
        var date = Assert.IsType<DateOnly>(before.Status.ValueDate);
        var future = before.Contracts.First(c => c.Symbol == "ES");
        var price = await Call<decimal?>(nameof(IMarketDataApi.GetFuturesPriceAsync), token, future.ContractId);
        Assert.True(price > 0);
        var expiry = future.LastTradeDate;
        var localContract = Environment.GetEnvironmentVariable("IFM_SELECTED_CONTRACT_FILE");
        var chain = string.IsNullOrWhiteSpace(localContract)
            ? await Call<FuturesOptionContractReadModel[]>(nameof(IMarketDataApi.GetFuturesOptionChainContractsAsync), token, future.ContractId, expiry)
            : new[] { JsonSerializer.Deserialize<FuturesOptionContractReadModel>(await File.ReadAllTextAsync(localContract, token))! };
        if (!string.IsNullOrWhiteSpace(localContract))
        {
            using var stored = JsonDocument.Parse(await File.ReadAllTextAsync(localContract, token));
            var payload = stored.RootElement.GetProperty("ReferencePayload").GetString()!;
            Assert.StartsWith("\\x", payload);
            chain[0] = ReferencePayloadCodec.ReadOption(Convert.FromHexString(payload[2..]), chain[0]);
        }
        Save("chain-selection.json", new { future.ContractId, Price = price, Expiry = expiry, Contracts = chain.Length });
        var selected = chain.Where(c => c.OptionType.Contains("Call", StringComparison.OrdinalIgnoreCase) || c.OptionType == "C")
            .OrderBy(c => Math.Abs(c.StrikePrice - (double)price!.Value)).First();
        var owner = new TickerStreamOwner("SelectedOptionVerification", Guid.NewGuid().ToString("N"), "quote-pricing-only");
        Save("subscription.json", new { owner, Contract = selected, NoOrders = true, MaximumPaidDataUsd = 0 });
        var snapshots = new List<MarketCompositionSnapshot>();
        var requested = false;
        try
        {
            requested = true; // Accepted demand survives cancellation; always release, including failed acquisition.
            Assert.True(await Call<bool>(nameof(IMarketDataApi.AcquireMonitoredOptionAsync), token, owner,selected,date));
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < TimeSpan.FromSeconds(90))
            {
                await CheckFutures(token);
                var snapshot = await Call<MarketCompositionSnapshot?>(nameof(IMarketDataApi.CaptureOptionRiskAsync), token, selected.ContractId, date);
                if (snapshot is not null)
                {
                    Save("last-capture.json",snapshot);
                    var row = Assert.Single(snapshot.Instruments, r => r.Instrument.ContractId == selected.ContractId);
                    var quote = Assert.IsType<TomasAI.IFM.Shared.MarketData.Contracts.Pricing.OptionPricingQuote>(row.Instrument.Quote);
                    var context = Assert.IsType<TomasAI.IFM.Shared.MarketData.Contracts.Pricing.OptionPricingContext>(row.Instrument.Pricing);
                    var valuation = Assert.IsType<OptionPricingValue>(row.Valuation);
                    Assert.True(quote.Bid > 0 && quote.Ask >= quote.Bid && quote.BidSize > 0 && quote.AskSize > 0);
                    Assert.True(snapshot.EvaluatedAtUtc - quote.ReceivedAtUtc <= TimeSpan.FromMilliseconds(context.MaximumQuoteAgeMilliseconds));
                    Assert.True(snapshot.ValidUntilUtc > snapshot.EvaluatedAtUtc);
                    Assert.True(double.IsFinite(valuation.ImpliedVolatility) && valuation.ImpliedVolatility > 0);
                    Assert.InRange(valuation.Delta, 0, 1);
                    Assert.True(new[] { valuation.Gamma, valuation.Theta, valuation.Vega, valuation.Rho, valuation.TheoreticalPrice }.All(double.IsFinite));
                    Assert.True(Math.Abs(valuation.TheoreticalPrice - (double)((quote.Bid + quote.Ask) / 2)) < 0.10);
                    if (snapshots.Count == 0 || snapshots[^1].Instruments[0].Instrument.Quote!.Sequence != quote.Sequence)
                    {
                        snapshots.Add(snapshot); Save("quote-pricing-updates.json", snapshots);
                    }
                    if (snapshots.Count >= 3 && snapshots.Select(s => s.Instruments[0].Valuation!.TheoreticalPrice).Distinct().Count() > 1) break;
                }
                await Task.Delay(250, token);
            }
            Assert.True(snapshots.Count >= 3, "Fewer than three fresh, distinct quote updates.");
            Assert.True(snapshots.Select(s => s.Instruments[0].Valuation!.TheoreticalPrice).Distinct().Count() > 1, "The calculated price did not update.");
        }
        finally
        {
            if (requested)
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(130));
                var released = await Call<bool>(nameof(IMarketDataApi.ReleaseMonitoredOptionAsync), cleanup.Token,owner,selected.ContractId);
                Save("release.json", new { Released = released, owner, selected.ContractId, AtUtc = DateTimeOffset.UtcNow });
                Assert.True(released);
            }
        }
        for (var i = 0; i < 30; i++) { await CheckFutures(token); await Task.Delay(1000, token); }
        var after = await Call<MarketDataReadSnapshot>(nameof(IMarketDataApi.GetBackendReadSnapshotAsync), token);
        Save("after.json", after);
        Assert.False(after.NativeOptionWorkload!.ReplacementPending);
        Assert.True(after.NativeOptionWorkload.NativeResourceProofsComplete);

        Assert.DoesNotContain(after.NativeOptionWorkload?.OptionScopes ?? [], s => s.Contains(owner.WorkflowId, StringComparison.Ordinal));
        Assert.Equal((before.NativeOptionWorkload?.OptionScopes ?? []).Order().ToArray(), (after.NativeOptionWorkload?.OptionScopes ?? []).Order().ToArray());
        var traffic = futures.Select(first => new { first.Dataset, AdditionalEvents = Counter(after.Status.Datasets.Single(d => d.Role == "Futures" && d.Dataset == first.Dataset), "Provider events processed") - Counter(first, "Provider events processed") }).ToArray();
        Assert.All(traffic, t => Assert.True(t.AdditionalEvents > 0));
        Save("verification.json", new { Passed = true, Contract = selected.ContractId, Owner = owner, DistinctQuotes = snapshots.Count, FuturesSamples = samples, FuturesTraffic = traffic, Released = true, NoOrders = true, MaximumPaidDataUsd = 0 });
    }
}
