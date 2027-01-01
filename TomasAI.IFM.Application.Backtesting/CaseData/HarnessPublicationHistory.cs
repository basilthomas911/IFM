using System.Security.Cryptography;
using System.Text.Json;

namespace TomasAI.IFM.Application.Backtesting.CaseData;

public sealed record HarnessPublicationItem<T>(long Sequence, Guid Id, T Value);
public sealed record HarnessPublicationPage<T>(HarnessRunScope Owner, long EarliestSequence, long ThroughSequence,
    long NextSequence, bool RetentionGap, bool HasMore, HarnessPublicationItem<T>[] Items);

/// <summary>Display-only bounded history with one atomic snapshot/follow cut; no business or render acknowledgements.</summary>
public sealed class HarnessPublicationHistory<T>(HarnessRunScope owner, int capacity)
{
    readonly object gate = new();
    readonly Queue<(long Sequence, Guid Id, byte[] Bytes)> rows = new();
    readonly Dictionary<Guid, byte[]> identities = new();
    long sequence;

    public long Append(HarnessRunScope scope, Guid id, T value)
    {
        RequireOwner(scope);
        if (capacity is < 1 or > 8192 || id == Guid.Empty || value is null)
            throw new InvalidDataException("HARNESS.PUBLICATION.INVALID");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        if (bytes.Length > 128 * 1024) throw new InvalidDataException("HARNESS.PUBLICATION.SIZE");
        var hash = SHA256.HashData(bytes);
        lock (gate)
        {
            if (identities.TryGetValue(id, out var prior))
            {
                if (!hash.AsSpan().SequenceEqual(prior)) throw new InvalidDataException("HARNESS.PUBLICATION.IDENTITY_CONFLICT");
                return rows.Single(row => row.Id == id).Sequence;
            }
            var next = checked(++sequence); rows.Enqueue((next, id, bytes)); identities.Add(id, hash);
            while (rows.Count > capacity) identities.Remove(rows.Dequeue().Id);
            return next;
        }
    }

    public HarnessPublicationPage<T> Read(HarnessRunScope scope, long afterSequence, int pageSize)
    {
        RequireOwner(scope);
        if (afterSequence < 0 || pageSize is < 1 or > 8192) throw new ArgumentOutOfRangeException(nameof(afterSequence));
        lock (gate)
        {
            if (afterSequence > sequence) throw new InvalidDataException("HARNESS.PUBLICATION.FUTURE_CURSOR");
            var first = rows.Count == 0 ? sequence + 1 : rows.Peek().Sequence;
            var selected = rows.Where(row => row.Sequence > afterSequence).Take(pageSize).ToArray();
            var next = selected.LastOrDefault().Sequence;
            if (selected.Length == 0) next = afterSequence;
            return new(owner, first, sequence, next, afterSequence < first - 1, next < sequence,
                selected.Select(row => new HarnessPublicationItem<T>(row.Sequence, row.Id, JsonSerializer.Deserialize<T>(row.Bytes)!)).ToArray());
        }
    }

    void RequireOwner(HarnessRunScope scope)
    {
        if (owner.RunId == Guid.Empty || owner.Generation <= 0 || owner != scope)
            throw new InvalidOperationException("HARNESS.PUBLICATION.OWNER_FENCED");
    }
}
