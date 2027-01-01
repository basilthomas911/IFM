namespace TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

/// <summary>Cold financial evidence bounds. The full snapshot envelope includes the
/// individually bounded snapshot plus its actual decisions and protection proof.</summary>
public static class EsDailySubmissionInputLimits
{
    public const int LegacyMaximumBytes = 1_048_576;
    public const int SnapshotEnvelopeMaximumBytes = 2_097_152;

    public static bool IsSnapshot(ReadOnlySpan<byte> input)
        => input.StartsWith("IFM.ESDAILY.SNAPSHOT.RISK.v1\n"u8);

    public static bool IsWithinBound(byte[]? input)
        => input is not null && input.Length <=
            (IsSnapshot(input) ? SnapshotEnvelopeMaximumBytes : LegacyMaximumBytes);
}
