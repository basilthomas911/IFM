using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

/// <summary>Actual native quote decode plus actual isolated emulator execution.
/// Orders are explicit component test inputs, not strategy actor submissions.</summary>
public sealed class ControlledExecutableQuoteTests
{
    sealed class FixtureFactAttribute : FactAttribute
    { public FixtureFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_CONTROLLED_ES_EXECUTABLE_FIXTURES") is not { Length: > 0 }) Skip = "Explicit synthetic executable quote fixtures required."; } }

    [FixtureFact]
    public async Task Native_quote_only_books_fill_fresh_passive_entry_and_exit_without_publishing_trades()
    {
        using var fixtures = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(
            Environment.GetEnvironmentVariable("IFM_CONTROLLED_ES_EXECUTABLE_FIXTURES")!, "CONTROLLED-NOT-HISTORICAL.json")));
        List<object> reports = [];
        foreach (var fixture in fixtures.RootElement.EnumerateArray())
        {
            var kind = fixture.GetProperty("Scenario").GetString()!;
            var dataset = JsonSerializer.Deserialize<ReplayEsDataset>(await File.ReadAllBytesAsync(fixture.GetProperty("Dataset").GetProperty("Path").GetString()!))!;
            var time = new ReplayTimeProvider(dataset.InitialHistoryStartUtc, new(Guid.NewGuid(), 1));
            var brokerClock = new BacktestingEmulatorClock(time);
            var scenario = brokerClock.CreateScenario("CONTROLLED", 1_000_000, 1, TimeSpan.FromSeconds(1), slippageTicks: 0);
            var ledger = new EmulatorLedger(scenario, brokerClock);
            var entry = new DateTimeOffset(2026, 11, 4, kind == "morning-bull" ? 14 : 18, kind == "morning-bull" ? 33 : 30, 0, TimeSpan.Zero);
            var exit = new DateTimeOffset(2026, 11, 4, kind == "morning-bull" ? 14 : 18, kind == "morning-bull" ? 34 : 31, 0, TimeSpan.Zero);
            var direction = kind == "morning-bull" ? 1 : -1;
            var temporary = Path.Combine(Path.GetTempPath(), "executable-es-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temporary);
            try
            {
                await using var child = new BacktestingFileReplayProcess(dataset.ReplayExecutable!, temporary, time.Identity.RunId,
                    1, time.WorkerGenerationId, dataset.ValueDate, time.GetUtcNow(), TimeSpan.FromMinutes(1), default, initialSessionEpoch: time.WorkerGenerationId);
                child.Register(dataset.Instrument, dataset.Publisher, dataset.Contract, 250_000_000, true);
                child.RegisterSource(1, [dataset.Instrument]); child.CompleteWarmup(dataset.Instrument);
                var archive = Assert.Single(dataset.MarketArchives);
                await using var file = await VerifiedReplayArchive.OpenAsync(archive.Path, archive.Bytes, archive.Sha256, default);
                ulong sequence = 0; int trades = 0, quoteOnly = 0, fills = 0, timerCallbacks = 0; DateTimeOffset? entryFill = null, exitFill = null;
                await foreach (var raw in child.ReadReplayMbp10Async(file.Input, archive.Path, archive.Bytes, archive.Sha256, "GLBX.MDP3", 1, TimeSpan.FromSeconds(5)))
                {
                    var at = ReplayInputMerge.ClockInstant(raw.AvailableNs);
                    // A filled order may still own its scheduled expiry callback.
                    // Admit and dispatch the real logical timer before crossing it;
                    // never skip deadlines merely because this is a file harness.
                    while (time.NextTimerUtc is { } due && due <= at)
                    {
                        time.AdvanceClockTo(due); child.AdvanceClock(due);
                        using (time.EnterReplayFrame(time.Identity.RunId, time.WorkerGenerationId, Guid.NewGuid()))
                            timerCallbacks += time.DispatchDueTimers();
                    }
                    time.AdvanceClockTo(at); child.AdvanceClock(at);
                    var row = raw; row.Sequence = ++sequence; var batch = child.Apply(row); child.Acknowledge(sequence);
                    var isTrade = (raw.Presence & 2) != 0;
                    Assert.True((raw.Presence & 1) != 0);
                    Assert.Equal(isTrade ? 2u : 1u, batch.Count);
                    if (isTrade) trades++; else { quoteOnly++; Assert.Equal(0u, raw.TradeSize); }
                    var quote = new EmulatorQuote(dataset.Contract, raw.Bid / 1_000_000_000m, raw.Ask / 1_000_000_000m,
                        100, 100, at.UtcDateTime, 1, (long)sequence, brokerClock.IsolationScope + "/Databento/GLBX.MDP3/1/10252/controlled-v6");
                    var matched = ledger.PublishBacktestingQuote(brokerClock, quote); fills += matched;
                    if (matched > 0)
                    {
                        Assert.False(isTrade); // Only added real native BBO, never a fabricated fill call.
                        if (entryFill is null) { entryFill = at; Assert.Single(ledger.Snapshot().Positions); }
                        else { exitFill = at; Assert.Empty(ledger.Snapshot().Positions); }
                    }
                    if (isTrade && (at == entry.AddTicks(10) || at == exit.AddTicks(10)))
                    {
                        var closing = at == exit.AddTicks(10); var signedQuantity = closing ? -direction : direction;
                        var limit = signedQuantity > 0 ? quote.Bid : -quote.Ask;
                        var order = new FrameworkOrderRequest("CONTROLLED", closing ? "exit" : "entry", Guid.NewGuid(), Guid.NewGuid(),
                            FrameworkOrderShape.FuturesOutright, closing, [new(Guid.NewGuid(), dataset.Contract, signedQuantity, null, null, null, 50)],
                            limit, limit, limit, .25m, at.UtcDateTime.AddSeconds(1), "synthetic component approval", "synthetic v6 BBO", 1000, 1000);
                        Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch, ledger.Place(order).Outcome);
                        Assert.Equal(0, ledger.PublishBacktestingQuote(brokerClock, quote)); // Original book cannot execute passive order.
                    }
                }
                Assert.Equal(fixture.GetProperty("OriginalTradeRecords").GetInt32(), trades);
                Assert.Equal(fixture.GetProperty("AddedQuoteOnlyRecords").GetInt32(), quoteOnly);
                Assert.Equal(2, fills); Assert.NotNull(entryFill); Assert.NotNull(exitFill);
                Assert.InRange(entryFill!.Value - entry, TimeSpan.Zero, TimeSpan.FromSeconds(1));
                Assert.InRange(exitFill!.Value - exit, TimeSpan.Zero, TimeSpan.FromSeconds(1));
                Assert.Empty(ledger.Snapshot().Positions);
                reports.Add(new { Scenario = kind, Trades = trades, QuoteOnly = quoteOnly, Fills = fills, EntryFill = entryFill,
                    ExitFill = exitFill, Cash = ledger.Snapshot().CashBalance, Source = archive.Sha256, Engine = dataset.ReplayExecutable!.Sha256,
                    ActualNativeQuoteOnlyNoTrade = true, TimerCallbacks = timerCallbacks, ZeroSlippageTicks = scenario.ReplaySlippageTicks });
            }
            finally { Directory.Delete(temporary, true); }
        }
        if (Environment.GetEnvironmentVariable("IFM_CONTROLLED_EXECUTABLE_QUOTE_REPORT") is { Length: > 0 } path)
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { Scope = "SYNTHETIC_ActualNativeAndEmulator_Component_NotActorRoundtrip", Cases = reports, PaidData = false, LiveOrders = false }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
