using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

[JsonConverter(typeof(EsDailyCanonicalJsonConverter))]
public abstract record EsDailyCanonicalValue
{
    public sealed record Null : EsDailyCanonicalValue;
    public sealed record Boolean(bool Value) : EsDailyCanonicalValue;
    public sealed record String(string Value) : EsDailyCanonicalValue;
    public sealed record Integer(string Value) : EsDailyCanonicalValue;
    public sealed record Decimal(string Value) : EsDailyCanonicalValue;
    public sealed record Float64(ulong Bits) : EsDailyCanonicalValue;
    public sealed record Float32(uint Bits) : EsDailyCanonicalValue;
    public sealed record List(ImmutableArray<EsDailyCanonicalValue> Values) : EsDailyCanonicalValue;
    // Entry array deliberately permits duplicate input names so the encoder can reject them.
    public sealed record Map(ImmutableArray<KeyValuePair<string, EsDailyCanonicalValue>> Entries) : EsDailyCanonicalValue;
}

/// <summary>Explicit transport bounds; these are not business completeness requirements.</summary>
public sealed record EsDailyCanonicalLimits(int MaxDepth, int MaxBytes, int MaxCollectionCount);

public static partial class EsDailyCanonical
{
    public const string Version = "EsDailyCanonical.v1";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static byte[] Encode(EsDailyCanonicalValue value, EsDailyCanonicalLimits limits, string version = Version)
    {
        Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("Canonical.Encode");
        if (version != Version) throw new NotSupportedException($"Unsupported canonical encoding: {version}");
        ArgumentNullException.ThrowIfNull(limits);
        if (limits.MaxDepth < 1 || limits.MaxBytes < 1 || limits.MaxCollectionCount < 0) throw new ArgumentOutOfRangeException(nameof(limits));
        using var stream = new MemoryStream();
        void Bytes(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length > limits.MaxBytes - stream.Length) throw new InvalidDataException("Canonical byte limit exceeded.");
            stream.Write(bytes);
        }
        void Tag(byte tag) { Span<byte> b = stackalloc byte[1]; b[0] = tag; Bytes(b); }
        void Count(int count) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, checked((uint)count)); Bytes(b); }
        void Text(byte tag, string text) { Tag(tag); var length = Utf8.GetByteCount(text); if (length > limits.MaxBytes - stream.Length - 4) throw new InvalidDataException("Canonical byte limit exceeded."); var b = Utf8.GetBytes(text); Count(b.Length); Bytes(b); }
        void Collection(int count) { if (count > limits.MaxCollectionCount) throw new InvalidDataException("Canonical collection limit exceeded."); Count(count); }
        void Write(EsDailyCanonicalValue node, int depth)
        {
            if (depth > limits.MaxDepth) throw new InvalidDataException("Canonical depth limit exceeded.");
            switch (node)
            {
                case EsDailyCanonicalValue.Null: Tag((byte)'N'); break;
                case EsDailyCanonicalValue.Boolean b: Tag((byte)'B'); Tag(b.Value ? (byte)1 : (byte)0); break;
                case EsDailyCanonicalValue.String s: Text((byte)'S', s.Value); break;
                case EsDailyCanonicalValue.Integer i: Text((byte)'I', NormalizeInteger(i.Value)); break;
                case EsDailyCanonicalValue.Decimal d: Text((byte)'D', NormalizeDecimal(d.Value)); break;
                case EsDailyCanonicalValue.Float64 f:
                    Tag((byte)'F'); Span<byte> b8 = stackalloc byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b8, f.Bits); Bytes(b8); break;
                case EsDailyCanonicalValue.Float32 f:
                    Tag((byte)'f'); Span<byte> b4 = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b4, f.Bits); Bytes(b4); break;
                case EsDailyCanonicalValue.List l:
                    if (l.Values.IsDefault) throw new InvalidDataException("Uninitialized list.");
                    Tag((byte)'L'); Collection(l.Values.Length); foreach (var item in l.Values) Write(item, depth + 1); break;
                case EsDailyCanonicalValue.Map m:
                    if (m.Entries.IsDefault) throw new InvalidDataException("Uninitialized map.");
                    if (m.Entries.Length > limits.MaxCollectionCount) throw new InvalidDataException("Canonical collection limit exceeded.");
                    long keyBytes = 0; foreach (var entry in m.Entries) { keyBytes += Utf8.GetByteCount(entry.Key) + 5L; if (keyBytes > limits.MaxBytes - stream.Length) throw new InvalidDataException("Canonical map key byte limit exceeded."); }
                    var entries = m.Entries.Select(e => (e.Key, e.Value, Bytes: Utf8.GetBytes(e.Key))).ToArray();
                    if (entries.Select(e => e.Key).Distinct(StringComparer.Ordinal).Count() != entries.Length) throw new InvalidDataException("Duplicate canonical map key.");
                    Array.Sort(entries, (a, b) => a.Bytes.AsSpan().SequenceCompareTo(b.Bytes));
                    Tag((byte)'M'); Collection(entries.Length);
                    foreach (var entry in entries) { Text((byte)'S', entry.Key); Write(entry.Value, depth + 1); } break;
                default: throw new InvalidDataException("Unknown or null canonical structural node.");
            }
        }
        Write(value, 1);
        return stream.ToArray();
    }

    public static string Hash(EsDailyCanonicalValue value, EsDailyCanonicalLimits limits, string version = Version) => Convert.ToHexStringLower(SHA256.HashData(Encode(value, limits, version)));

    public static string NormalizeInteger(string text)
    {
        if (text is null || !Regex.IsMatch(text, @"\A-?(0|[1-9][0-9]*)\z", RegexOptions.CultureInvariant)) throw new InvalidDataException("Invalid exact integer.");
        return text == "-0" ? "0" : text;
    }

    public static string NormalizeDecimal(string text)
    {
        if (text is null || !Regex.IsMatch(text, @"\A-?(0|[1-9][0-9]*)(\.[0-9]+)?\z", RegexOptions.CultureInvariant)) throw new InvalidDataException("Invalid exact decimal.");
        var normalized = text.Contains('.') ? text.TrimEnd('0').TrimEnd('.') : text;
        return normalized == "-0" ? "0" : normalized;
    }
}

public static partial class EsDailyCanonicalIdentity
{
    public static string EvaluationId(string environmentNamespace, string scope, Guid trigger, string strategy, EsDailyCanonicalLimits limits) => StrategyId("EsDailyEvaluation.v1", "esdaily.eval.v1:", environmentNamespace, scope, trigger, strategy, limits);
    public static string SnapshotId(string environmentNamespace, string scope, Guid trigger, string strategy, EsDailyCanonicalLimits limits) => StrategyId("EsDailySnapshot.v1", "esdaily.snapshot.v1:", environmentNamespace, scope, trigger, strategy, limits);
    public static string GroupId(string environmentNamespace, string scope, Guid trigger, EsDailyCanonicalLimits limits) => Derive("esdaily.group.v1:", limits, "EsDailySelectionGroup.v1", environmentNamespace, scope, trigger.ToString("D"));
    private static string StrategyId(string tag, string prefix, string ns, string scope, Guid trigger, string strategy, EsDailyCanonicalLimits limits)
    {
        if (strategy is not ("MorningBull" or "MorningBear" or "AfternoonBullFade" or "AfternoonBearExtension")) throw new ArgumentException("Unknown strategy code.", nameof(strategy));
        return Derive(prefix, limits, tag, ns, scope, trigger.ToString("D"), strategy, "Daily");
    }
    private static string Derive(string prefix, EsDailyCanonicalLimits limits, params string[] values) => prefix + EsDailyCanonical.Hash(new EsDailyCanonicalValue.List(values.Select(v => (EsDailyCanonicalValue)new EsDailyCanonicalValue.String(v ?? throw new ArgumentNullException(nameof(values)))).ToImmutableArray()), limits);
}


