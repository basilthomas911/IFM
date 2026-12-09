using System.Security.Cryptography;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Recovery;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayTradeRecoveryReadTests
{
    [Fact]
    public async Task RecoveryReadsPersistedRunIntentAndNeverInventsAnEmptyOrSuccessfulRestoration()
    {
        var start = new DateTimeOffset(2026, 11, 4, 14, 0, 0, TimeSpan.Zero);
        var clock = new ReplayTimeProvider(start.AddMinutes(1), new(Guid.NewGuid(), 1));
        var date = new DateOnly(2026, 11, 4);
        var path = Path.Combine(Path.GetTempPath(), "ifm-recovery-seed-" + Guid.NewGuid().ToString("N") + ".jsonl");
        try
        {
            var sourceHash = new string('a', 64);
            var json = JsonSerializer.Serialize(new { hd = new { rtype = 33, publisher_id = 1, instrument_id = 42,
                ts_event = ((start.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100).ToString() },
                open = "7400000000000", high = "7401000000000", low = "7399000000000", close = "7400000000000", volume = "17" });
            var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new {
                Version = 1, Dataset = "GLBX.MDP3", SourceSha256 = sourceHash, Ordinal = 1, Json = json }) + "\n");
            await File.WriteAllBytesAsync(path, bytes);
            var source = new ReplayWarmupBarSource("GLBX.MDP3", sourceHash, path, bytes.Length,
                Convert.ToHexStringLower(SHA256.HashData(bytes)), "ES20261218", "ESZ6", 42, 1, start, start.AddMinutes(1));
            var archive = await ReplayWarmupBarArchive.OpenAsync(source, clock, default);
            var store = Substitute.For<ITradeFeedRecoveryStore>();
            var host = new ReplaySeedHostServices(clock, [archive], new CmeFuturesMarketSessionCalendar(), tradeRecovery: store);
            TradeFeedRecoveryRegistration[] rows = [new("101.701.1901.1501", date, ["unsupported-option"], start)];
            store.ReadAsync(date, Arg.Any<CancellationToken>()).Returns(rows);
            Assert.Same(rows, await host.ReadTradeFeedRecoveryAsync(date));
            await Assert.ThrowsAsync<ReplayNoCoverageException>(() => host.LoadTradeFeedRecoveryAsync(rows[0].TradeId, date));
            await Assert.ThrowsAsync<ReplayNoCoverageException>(() => host.ReadTradeFeedRecoveryAsync(date.AddDays(-1)));
            await store.Received(1).ReadAsync(date, Arg.Any<CancellationToken>());
            store.ReadAsync(date, Arg.Any<CancellationToken>()).Returns(Task.FromException<TradeFeedRecoveryRegistration[]>(new IOException("store unavailable")));
            await Assert.ThrowsAsync<IOException>(() => host.ReadTradeFeedRecoveryAsync(date));
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => host.ReadTradeFeedRecoveryAsync(date, cancelled.Token));
        }
        finally { File.Delete(path); }
    }
}
