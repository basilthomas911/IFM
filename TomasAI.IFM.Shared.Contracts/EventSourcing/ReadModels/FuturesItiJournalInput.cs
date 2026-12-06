namespace TomasAI.IFM.Shared.EventSourcing.ViewModels;

/// <summary>A frozen input admitted to the durable ITI journal.</summary>
public sealed record FuturesItiJournalInput(Guid CommandId, string Stream, string Dataset, int PublisherId,
    long InstrumentId, Guid Epoch, long Ordinal, long MarketTicks, byte[] Payload);
/// <summary>An original durable input and its journal sequence.</summary>
public sealed record FuturesItiStoredInput(long Id, string Stream, byte[] Payload);
/// <summary>A source epoch retired by a committed successor bridge.</summary>
public sealed record FuturesItiRetiredEpoch(string Stream, Guid Epoch, long LastOrdinal);
