using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Synthetic source-validation cases using the actual native parser.
/// Genuine archive/catalog evidence is produced separately by the offline probe.</summary>
public sealed class ReplayDefinitionPreparationTests : IDisposable
{
    sealed class NativeFactAttribute : FactAttribute
    {
        public NativeFactAttribute()
        { if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY"))) Skip = "Requires the actual native definition parser."; }
    }
    readonly string root = Path.Combine(Path.GetTempPath(), "ifm-replay-definitions-" + Guid.NewGuid().ToString("N"));
    static readonly DateTimeOffset At = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    static readonly ulong Ns = (ulong)(At.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
    static readonly string SourceHash = new('a', 64);
    static string Definition(uint instrument, ulong time, string action = "A", int multiplier = 50) =>
        JsonSerializer.Serialize(new { hd = new { rtype = 19, publisher_id = 1, instrument_id = instrument, ts_event = time.ToString() },
            ts_recv = time.ToString(), raw_symbol = "ESZ6", asset = "ES", instrument_class = "F", security_update_action = action,
            underlying_id = 0, contract_multiplier = multiplier, min_price_increment = "250000000", currency = "USD", exchange = "XCME" });
    static string Row(ulong ordinal, string json, string? hash = null) => JsonSerializer.Serialize(new
        { Version = 1, Dataset = "GLBX.MDP3", SourceSha256 = hash ?? SourceHash, Ordinal = ordinal, Json = json });
    ReplayDefinitionSource Source(string text)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".jsonl");
        var bytes = Encoding.UTF8.GetBytes(text); File.WriteAllBytes(path, bytes);
        return new("GLBX.MDP3", SourceHash, path, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
    static NativeMarketDataRuntime Native() => new(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")!);

    [NativeFact]
    public async Task AvailabilityIsAsOfFileOrderAndMetadataIsNativeMapped()
    {
        await using var native = Native();
        var source = Source(Row(1, Definition(42, Ns - 2)) + "\n" + Row(2, Definition(42, Ns + 1, multiplier: 1)) + "\n"
            + Row(3, Definition(99, Ns - 1)) + "\n");
        var prepared = await ReplayDefinitionPreparation.ReadAsync(native, source, At, CancellationToken.None);
        var definition = Assert.Single(prepared.Definitions);
        Assert.Equal(42u, definition.InstrumentId);
        Assert.Equal(50, definition.Summary.ContractMultiplier);
        Assert.Equal(250_000_000, definition.Summary.MinimumPriceIncrement);
        Assert.Equal(3, prepared.SourceDefinitions); Assert.Equal(2, prepared.FutureDefinitions);
        Assert.Equal(SourceHash, prepared.SourceSha256);
    }

    [NativeFact]
    public async Task DeletionDoesNotResurrectAnEarlierDefinition()
    {
        await using var native = Native();
        var source = Source(Row(1, Definition(42, Ns - 2)) + "\n" + Row(2, Definition(42, Ns - 1, "D")) + "\n");
        var prepared = await ReplayDefinitionPreparation.ReadAsync(native, source, At, CancellationToken.None);
        Assert.Empty(prepared.Definitions);
    }

    [NativeFact]
    public async Task ChangedOriginDuplicateOrdinalAndTruncatedConversionAreRejected()
    {
        await using var native = Native();
        foreach (var text in new[] { Row(1, Definition(42, Ns), new string('b', 64)) + "\n",
            Row(2, Definition(42, Ns)) + "\n" + Row(2, Definition(42, Ns)) + "\n", Row(1, Definition(42, Ns)) })
            await Assert.ThrowsAsync<InvalidDataException>(() => ReplayDefinitionPreparation.ReadAsync(native, Source(text), At, CancellationToken.None));
    }

    [NativeFact]
    public async Task HashCancellationAndUnboundedLinesNeverProducePreparedCoverage()
    {
        await using var native = Native();
        var source = Source(Row(1, Definition(42, Ns)) + "\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => ReplayDefinitionPreparation.ReadAsync(native,
            source with { PreparedSha256 = new string('0', 64) }, At, CancellationToken.None));
        using var stopping = new CancellationTokenSource(); stopping.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReplayDefinitionPreparation.ReadAsync(native, source, At, stopping.Token));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReplayDefinitionPreparation.ReadAsync(native,
            Source(new string('x', 512 * 1024 + 1) + "\n"), At, CancellationToken.None));
    }

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
