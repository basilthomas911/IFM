using File = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileEffects;
using Directory = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreDirectoryEffects;
using FileStream = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileStream;
using FileInfo = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileInfo;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Immutable original-input evidence, durably stored before a degraded
/// actor handoff or queue acknowledgement. Never participates in replay mode.</summary>
public sealed class EsDailyInputRecoveryJournal(EsDailyNativeInputQueue queue)
{
    public bool Enabled => queue.SupportsLiveRecovery;
    readonly Lock gate = new();
    sealed record Record(int Version, string Sha256, string Reason, byte[] OriginalSources);
    static byte[] Bytes(IReadOnlyList<GenerateFuturesItiSignalCommand> sources)
        => MessagePack.MessagePackSerializer.Serialize(sources.Select(source => source.JournalPayload ?? FuturesItiJournalEnvelope.Encode(source)).ToArray());
    string FileFor(IReadOnlyList<GenerateFuturesItiSignalCommand> sources)
        => Path.Combine(queue.RecoveryDirectory, $"{sources[0].CommandId:N}-{sources[^1].CommandId:N}.json");
    public bool Contains(IReadOnlyList<GenerateFuturesItiSignalCommand> sources)
    {
        if (!Enabled || !File.Exists(FileFor(sources))) return false;
        var record = JsonSerializer.Deserialize<Record>(File.ReadAllBytes(FileFor(sources)))
            ?? throw new InvalidDataException("ES_DAILY.RECOVERY_EVIDENCE_INVALID");
        var bytes = Bytes(sources);
        if (record.Version != 1 || record.Sha256 != Convert.ToHexStringLower(SHA256.HashData(bytes))
            || !record.OriginalSources.AsSpan().SequenceEqual(bytes))
            throw new InvalidDataException("ES_DAILY.RECOVERY_EVIDENCE_CONFLICT");
        return true;
    }
    public void Preserve(IReadOnlyList<GenerateFuturesItiSignalCommand> sources, string reason)
    {
        lock (gate) PreserveLocked(sources, reason);
    }
    void PreserveLocked(IReadOnlyList<GenerateFuturesItiSignalCommand> sources, string reason)
    {
        if (!Enabled) throw new InvalidOperationException("ES_DAILY.LIVE_INPUT_RECOVERY_ONLY");
        if (Contains(sources)) return;
        var bytes = Bytes(sources);
        Directory.CreateDirectory(queue.RecoveryDirectory);
        var path = FileFor(sources); var temporary = path + ".pending";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, new Record(1, Convert.ToHexStringLower(SHA256.HashData(bytes)), reason, bytes));
            file.Flush(true);
        }
        File.Move(temporary, path, overwrite: false);
    }
}
