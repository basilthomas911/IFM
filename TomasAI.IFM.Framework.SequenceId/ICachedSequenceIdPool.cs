namespace TomasAI.IFM.Framework.SequenceId;

/// <summary>A bounded, exclusively reserved slice of the existing global sequence allocator.</summary>
public interface ICachedSequenceIdPool
{
    string Owner { get; }
    SequenceName Sequence { get; }
    int Available { get; }

    /// <summary>Consumes prepared memory only. Exhaustion never queries, refills or waits.</summary>
    bool TryGetNext(out long identifier);

    /// <summary>Off-path preparation; may reserve PostgreSQL blocks and must not run in submission.</summary>
    ValueTask ReplenishAsync(CancellationToken cancellationToken = default);
}
