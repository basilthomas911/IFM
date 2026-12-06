using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Storage;

/// <summary>
/// Combines actor event-source database read and write capabilities.
/// </summary>
public interface IEventSourceActorDbContext :
    IObjectRepository<EventSourceDb.EventSourceActorDbContext>,
    EventSourceDb.IEventSourceActorDbReadContext,
    EventSourceDb.IEventSourceActorDbWriteContext,
    IDisposable,
    IAsyncDisposable
{
    /// <summary>Business clock shared by persistence and cold projector replay; IO leases remain physical.</summary>
    TimeProvider BusinessClock => TimeProvider.System;
    /// <summary>Gets the actor event-source database read capability.</summary>
    EventSourceDb.IEventSourceActorDbReadContext DbReader { get; }

    /// <summary>Gets the actor event-source database write capability.</summary>
    EventSourceDb.IEventSourceActorDbWriteContext DbWriter { get; }
}

/// <summary>Exclusive database resources for a caller-coordinated resident writer. Calls must be serialized by the owner.</summary>
public interface IEventSourceResidentSession : IAsyncDisposable
{
    /// <summary>Whether this connection remains usable; an uncertain commit permanently invalidates it.</summary>
    bool IsUsable { get; }
    /// <summary>The PostgreSQL backend holding the writer fence.</summary>
    int BackendProcessId { get; }
    /// <summary>Stable identity binding the database to its input journal.</summary>
    string JournalNamespace { get; }
    /// <summary>Executes supplied event and projection writes atomically on the owned connection.</summary>
    /// <typeparam name="T">The caller's result type.</typeparam>
    /// <param name="operation">The writes selected by the caller.</param>
    /// <param name="token">Cancels database work.</param>
    /// <returns>The result after a successful commit.</returns>
    Task<T> ExecuteAsync<T>(Func<EventSourceDb.EnlistedEventTransaction, CancellationToken, Task<T>> operation, CancellationToken token);
    /// <summary>Checks the owned connection without starting a worker or reconnecting.</summary>
    /// <param name="token">Cancels the probe.</param>
    /// <returns>Completion of the database probe.</returns>
    Task ProbeAsync(CancellationToken token);
}
