using System.Runtime.CompilerServices;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;
using Xunit;

namespace TomasAI.IFM.Application.Storage.UnitTests;

public sealed class NativeDbnRawArchiveLoaderTests
{
    const long Start = 1_000_000_000;
    static readonly RawArchiveScope Scope = new("ES20270319", new(2026, 12, 23), Start, Start + 1000);
    static ReplayMarketFrame Frame(ulong ordinal, long offset, byte presence = 3) => new()
    {
        Ordinal = ordinal, Schema = 1, Instrument = 42, Publisher = 1, Presence = presence,
        EventNs = Start + offset, ReceiveNs = Start + offset + 1, AvailableNs = Start + offset + 1,
        ProviderSequence = 17, Price = 7_400_000_000_000, TradeSize = 2, Action = (byte)'T',
        Bid = 7_399_750_000_000, Ask = 7_400_000_000_000, BidSize = 4, AskSize = 3
    };
    static async IAsyncEnumerable<ReplayMarketFrame> Decode(ReplayMarketFrame[] frames,
        [EnumeratorCancellation] CancellationToken token)
    {
        foreach (var frame in frames) { token.ThrowIfCancellationRequested(); yield return frame; }
        await Task.CompletedTask;
    }
    sealed class Fixture : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ifm-sf02-" + Guid.NewGuid().ToString("N") + ".fixture");
        public Fixture() => File.WriteAllBytes(Path, [1, 2, 3]);
        public RawDbnArchiveFile Source(string id = "original") => new(id, Path, 3, "GLBX.MDP3", 1, 42, 1, Start, Start + 1000, Scope.ContractId);
        public void Dispose() => File.Delete(Path);
    }
    static NativeDbnRawArchiveLoader Loader(RawDbnArchiveFile[] sources, ReplayMarketFrame[] frames, int maximum = 20)
        => new((_, _, _, _, _, token) => Decode(frames, token), sources, TimeSpan.FromSeconds(5), maximum);

    [Fact]
    public async Task Prepares_real_file_once_then_cutoff_views_reuse_memory_without_database()
    {
        using var file = new Fixture(); var calls = 0;
        var frames = new[] { Frame(1, 100), Frame(2, 100), Frame(3, 300, 1) };
        var loader = new NativeDbnRawArchiveLoader((input, _, _, _, _, token) =>
        {
            calls++; Assert.Equal(3, input.Length); return Decode(frames, token);
        }, [file.Source()], TimeSpan.FromSeconds(5), 20);
        var reader = await PreparedRawArchiveReader.CreateAsync(loader, Scope, Start + 150);
        File.Delete(file.Path); // Further queries cannot reopen a source.
        var trades = await reader.GetRawFuturesTradeWindowAsync(Scope.ContractId, Scope.ValueDate,
            new TimeOnly(0, 0, 1), new TimeOnly(0, 0, 1).Add(TimeSpan.FromTicks(10)));
        Assert.Equal(2, trades.Count); Assert.All(trades, t => Assert.Equal(7400m, t.Price));
        var later = reader.WithEvaluationCutoff(Start + 400);
        Assert.Equal(RawArchiveQuoteStatus.Usable, later.GetQuoteAtOrBefore(Start + 400, 1000).Status);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Overlap_is_rejected_before_any_decode()
    {
        using var file = new Fixture();
        await Assert.ThrowsAsync<InvalidDataException>(() => Loader([file.Source(), file.Source("duplicate")], []).LoadAsync(Scope));
    }

    [Fact]
    public async Task Trade_and_quote_sources_can_overlap_when_selected_for_different_data_types()
    {
        using var file = new Fixture();
        var data = await Loader([file.Source() with { IncludeQuotes = false },
            file.Source("quotes") with { IncludeTrades = false }], [Frame(1, 100)]).LoadAsync(Scope);
        Assert.True(data.HasTradeCoverage); Assert.True(data.HasQuoteCoverage);
        Assert.Equal(2, data.Records.Count);
        Assert.Single(data.Records, r => r.Trade is not null);
        Assert.Single(data.Records, r => r.Quote is not null);
    }

    [Fact]
    public async Task A_gap_is_not_reported_as_complete_or_valid_empty_history()
    {
        using var file = new Fixture();
        await Assert.ThrowsAsync<RawArchiveCoverageException>(() => Loader([
            file.Source() with { CoverageEndNs = Start + 500 }], []).LoadAsync(Scope));
    }

    [Fact]
    public async Task Complete_empty_source_is_distinguished_from_a_gap()
    {
        using var file = new Fixture(); var data = await Loader([file.Source()], []).LoadAsync(Scope);
        Assert.True(data.HasTradeCoverage); Assert.True(data.HasQuoteCoverage); Assert.Empty(data.Records);
    }

    [Fact]
    public async Task Wrong_mapping_and_causal_regression_fail_instead_of_silently_dropping_rows()
    {
        using var file = new Fixture();
        var wrong = Frame(1, 100); wrong.Instrument = 43;
        await Assert.ThrowsAsync<InvalidDataException>(() => Loader([file.Source()], [wrong]).LoadAsync(Scope));
        await Assert.ThrowsAsync<InvalidDataException>(() => Loader([file.Source()], [Frame(1, 200), Frame(2, 100)]).LoadAsync(Scope));
    }

    [Fact]
    public async Task Source_length_and_requested_memory_limit_are_enforced_before_publication()
    {
        using var file = new Fixture();
        await Assert.ThrowsAsync<InvalidDataException>(() => Loader([file.Source() with { Bytes = 4 }], []).LoadAsync(Scope));
        await Assert.ThrowsAsync<InvalidDataException>(() => Loader([file.Source()], [Frame(1, 100), Frame(2, 200)], 1).LoadAsync(Scope));
    }

    [Fact]
    public async Task Book_only_updates_never_become_trades_and_provider_sequence_is_not_a_tick_id()
    {
        using var file = new Fixture(); var data = await Loader([file.Source()], [Frame(1, 100, 1), Frame(2, 200)]).LoadAsync(Scope);
        Assert.Null(data.Records[0].Trade); Assert.NotNull(data.Records[0].Quote);
        Assert.Null(data.Records[1].PersistedTickId); Assert.Equal(17, data.Records[1].Trade!.Sequence);
    }

    [Fact]
    public async Task Bulk_archives_filter_only_when_explicitly_declared_and_tick_ids_use_published_range()
    {
        using var file = new Fixture(); var other = Frame(1, 100); other.Instrument = 43;
        var data = await Loader([file.Source() with { ContainsOtherInstruments = true, TickIdBase = 1000 }],
            [other, Frame(2, 200)]).LoadAsync(Scope);
        Assert.Single(data.Records); Assert.Equal(1002L, data.Records[0].PersistedTickId);
        Assert.Equal(17L, data.Records[0].Trade!.Sequence);
    }

    [Fact]
    public async Task Wrong_contract_is_missing_coverage_instead_of_relabeling_the_file()
    {
        using var file = new Fixture();
        await Assert.ThrowsAsync<RawArchiveCoverageException>(() => Loader([file.Source()], []).LoadAsync(
            Scope with { ContractId = "ES20270618" }));
    }

    [Fact]
    public async Task Late_native_quote_withdrawal_invalidates_the_reader_until_a_new_book_arrives()
    {
        using var file = new Fixture();
        var valid = Frame(1, 200, 1);
        var withdrawal = Frame(2, 150, 1); withdrawal.AvailableNs = Start + 300; withdrawal.ReceiveNs = Start + 300;
        withdrawal.QuoteFlags = 4; withdrawal.Bid = 0; withdrawal.Ask = 0; withdrawal.BidSize = 0; withdrawal.AskSize = 0;
        var reader = await PreparedRawArchiveReader.CreateAsync(Loader([file.Source()], [valid, withdrawal]), Scope, Start + 400);
        Assert.Equal(RawArchiveQuoteStatus.Invalid, reader.GetQuoteAtOrBefore(Start + 400, 1000).Status);
    }
}
