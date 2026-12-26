namespace TomasAI.IFM.Application.Storage.EventSourceDb;

/// <summary>Optional replay-owned source reader. Absence retains normal PostgreSQL reads.</summary>
public interface IEsDailyOriginalJournalReaderFactory
{
    IEsDailyBoundedOriginalJournalReader Create(EsDailyJournalReadLimits limits);
}

/// <summary>Optional in-process observation of assigned events after the real append commits.</summary>
public interface IEsDailyCommittedJournalObserver
{
    void ObserveCommitted(string stream, TomasAI.IFM.Shared.EventSourcing.DomainEventCollection events, IReadOnlyList<EsDailyCommittedEventAssignment> assignments);
}

public readonly record struct EsDailyCommittedEventAssignment(long EventVersion,long StreamVersion);
