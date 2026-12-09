using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.TradeStrategySymbols;
using TomasAI.IFM.Application.Storage.ReferenceDb;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Shared.ViewModels;
using TomasAI.IFM.Shared.MarketData.Definitions;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class BacktestingInstrumentCatalogPreparationTests
{
    sealed class NativeFactAttribute : FactAttribute
    {
        public NativeFactAttribute()
        { if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY"))) Skip = "Requires actual native definition parsing."; }
    }
    [NativeFact]
    public async Task LostPublicationAcknowledgementReusesExactOriginalCatalogAndRejectsChangedRecords()
    {
        var at = new DateTimeOffset(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
        var ns = (ulong)(at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
        var path = Path.Combine(Path.GetTempPath(), "ifm-catalog-" + Guid.NewGuid().ToString("N") + ".jsonl");
        try
        {
            var json = JsonSerializer.Serialize(new { hd = new { rtype = 19, publisher_id = 1, instrument_id = 42, ts_event = ns.ToString() },
                ts_recv = ns.ToString(), raw_symbol = "ESZ6", asset = "ES", instrument_class = "F", security_update_action = "A",
                underlying_id = 0, contract_multiplier = 50, min_price_increment = "250000000", currency = "USD", exchange = "XCME",
                expiration = "1797604200000000000" });
            var originalHash = new string('a', 64);
            var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new {
                Version = 1, Dataset = "GLBX.MDP3", SourceSha256 = originalHash, Ordinal = 1, Json = json }) + "\n");
            await File.WriteAllBytesAsync(path, bytes);
            await using var parser = new NativeMarketDataRuntime(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")!);
            var prepared = await ReplayDefinitionPreparation.ReadAsync(parser, new("GLBX.MDP3", originalHash, path,
                bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes))), at, default);
            var clock = new ReplayTimeProvider(at, new(Guid.NewGuid(), 1)); var barrier = new ReplayCausalBarrier(clock.Identity);
            var store = Substitute.For<IInstrumentDefinitionStore>(); var database = Substitute.For<IReferenceDbReadContext>();
            InstrumentDefinitionSnapshot? committed = null; string? stored = null;
            store.GetSnapshotAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(committed));
            store.InsertAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<ExactInstrumentDefinition>(), Arg.Any<CancellationToken>())
                .Returns(call => { stored = call.Arg<ExactInstrumentDefinition>().Json; return Task.CompletedTask; });
            store.PublishAsync(Arg.Any<InstrumentDefinitionSnapshot>(), Arg.Any<IReadOnlyCollection<TradeStrategyProduct>>(), Arg.Any<CancellationToken>())
                .Returns(call => { committed = call.Arg<InstrumentDefinitionSnapshot>(); throw new IOException("committed but acknowledgment lost"); });
            store.GetSymbolsAsync(Arg.Any<Guid>(), TradeStrategyFamilyType.Futures, Arg.Any<CancellationToken>())
                .Returns([new() { Id = 1, Symbol = "ES", Currency = "USD", Exchange = "XCME", Description = "Synthetic ES product" }]);
            database.ReadInstrumentDefinitionJsonAsync(Arg.Any<Guid>(), "GLBX.MDP3", Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(call => Rows(call.Arg<int>() == 0 ? stored : null));
            var step = new ReplayInstrumentCatalogPreparation(() => prepared, clock, barrier, store, database,
                NullLogger<InstrumentDefinitionRefresh>.Instance);
            var context = new ApplicationStartupContext(new(2026, 11, 4), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            await Assert.ThrowsAsync<InvalidOperationException>(() => step.PrepareAsync(context, default));
            var root = barrier.BeginFrame(clock.Identity, 1);
            using (clock.EnterReplayFrame(clock.Identity.RunId, clock.WorkerGenerationId, root.FrameId))
            {
                await Assert.ThrowsAsync<IOException>(() => step.PrepareAsync(context, default));
                Assert.NotNull(committed);
                await step.PrepareAsync(context, default);
                await store.Received(1).PublishAsync(Arg.Any<InstrumentDefinitionSnapshot>(), Arg.Any<IReadOnlyCollection<TradeStrategyProduct>>(), Arg.Any<CancellationToken>());
                stored += " ";
                await Assert.ThrowsAsync<InvalidDataException>(() => step.PrepareAsync(context, default));
            }
            root.CompleteAfterDurableEffectsRegistered();
        }
        finally { File.Delete(path); }
    }
    static async IAsyncEnumerable<string> Rows(string? row, [EnumeratorCancellation] CancellationToken token = default)
    { token.ThrowIfCancellationRequested(); if (row is not null) yield return row; await Task.CompletedTask; }
}
