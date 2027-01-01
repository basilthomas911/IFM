namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed record EsDailyRetainedSourceFacts(Guid SourceEpoch, EsDailySourceFrame Frame,
    EsDailyWaveCheckpoint? BullWave, EsDailyWaveCheckpoint? BearWave,
    EsDailyWaveCheckpoint? ReplacedBullWave, EsDailyWaveCheckpoint? ReplacedBearWave, long AvailableNs);

/// <summary>Bounded process-local source views; eviction is explicit unavailability, never a latest-head read.</summary>
public sealed class EsDailySourceFactStore
{
    private readonly int capacity;
    private readonly object gate = new();
    private readonly Dictionary<(Guid, long), EsDailyRetainedSourceFacts> entries = new();
    private readonly Queue<(Guid, long)> order = new();
    private readonly HashSet<(Guid, long)> conflicts = new();
    public EsDailySourceFactStore(int capacity)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        this.capacity = capacity;
    }

    public void Record(Guid epoch, EsDailySourceFrame frame, EsDailyWaveCheckpoint? bullWave,
        EsDailyWaveCheckpoint? bearWave, EsDailyWaveCheckpoint? priorBullWave = null,
        EsDailyWaveCheckpoint? priorBearWave = null, long availableNs = 0)
    {
        EsDailyWaveCheckpoint? Replaced(EsDailyWaveCheckpoint? previous, EsDailyWaveCheckpoint? current)
            => previous is not null && current is not null && previous.DcOrdinal != current.DcOrdinal
                ? previous with { Replacement = EsDailyWaveSourceFacts.Tuple(frame) } : null;
        var value = new EsDailyRetainedSourceFacts(epoch, frame, bullWave, bearWave,
            Replaced(priorBullWave, bullWave), Replaced(priorBearWave, bearWave), availableNs);
        lock (gate)
        {
            var key = (epoch, frame.OriginalSourceOrdinal ?? frame.Ordinal);
            if (entries.TryGetValue(key, out var existing))
            {
                if ((existing with { AvailableNs = value.AvailableNs }) != value) conflicts.Add(key);
                return;
            }
            entries.Add(key, value); order.Enqueue(key);
            while (entries.Count > capacity) { var oldest = order.Dequeue(); entries.Remove(oldest); conflicts.Remove(oldest); }
        }
    }

    public bool IsConflicted(Guid epoch, long ordinal) { lock (gate) return conflicts.Contains((epoch, ordinal)); }

    public bool TryGet(Guid epoch, long ordinal, out EsDailyRetainedSourceFacts? value)
    {
        lock (gate)
        {
            if (conflicts.Contains((epoch, ordinal))) { value = null; return false; }
            return entries.TryGetValue((epoch, ordinal), out value);
        }
    }
}
