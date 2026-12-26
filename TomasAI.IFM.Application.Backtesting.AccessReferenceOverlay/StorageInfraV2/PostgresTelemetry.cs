using TomasAI.IFM.Application.Backtesting.CaseAccess;
using System.Data;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using Npgsql;

namespace TomasAI.IFM.Framework.Storage.Postgres;

/// <summary>Client provider-boundary timings. Never retries, changes cancellation, or changes a transaction outcome.
/// Npgsql may defer BEGIN until the first SQL command; these timings do not invent server-side phase durations.</summary>
public static class PostgresTelemetry
{
    public const string SourceName = "TomasAI.IFM.Storage.Postgres";
    public const string MeterName = SourceName;
    public static readonly ActivitySource Source = new(SourceName);
    static readonly Meter Meter = new(MeterName);
    static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("ifm.postgres.operation.duration", "ms");
    static readonly Counter<long> Completed = Meter.CreateCounter<long>("ifm.postgres.operation.completed");
    sealed class Identity { public string Id { get; } = Guid.NewGuid().ToString("N"); public bool Confirmed; }
    static readonly ConditionalWeakTable<NpgsqlTransaction, Identity> Transactions = new();
    static bool Enabled => Source.HasListeners() || Duration.Enabled || Completed.Enabled;

    public static Task OpenInstrumentedAsync(this NpgsqlConnection connection, CancellationToken cancellationToken = default)
        => !Enabled ? NormalEffectAccess.RunAsync("postgres-application",PostgresAccessRoute.Of(connection),"connect",()=>{NormalEffectAccess.RequirePostgresConfiguration(connection.ConnectionString);return connection.OpenAsync(cancellationToken);}) : ObserveAsync("connection.open", null, () => NormalEffectAccess.RunAsync("postgres-application",PostgresAccessRoute.Of(connection),"connect",()=>{NormalEffectAccess.RequirePostgresConfiguration(connection.ConnectionString);return connection.OpenAsync(cancellationToken);}));
    public static void OpenInstrumented(this NpgsqlConnection connection)
    { if (!Enabled) NormalEffectAccess.Run("postgres-application",PostgresAccessRoute.Of(connection),"connect",()=>{NormalEffectAccess.RequirePostgresConfiguration(connection.ConnectionString);connection.Open();}); else Observe("connection.open", null, ()=>NormalEffectAccess.Run("postgres-application",PostgresAccessRoute.Of(connection),"connect",()=>{NormalEffectAccess.RequirePostgresConfiguration(connection.ConnectionString);connection.Open();})); }
    public static void CloseInstrumented(this NpgsqlConnection connection)
    { if (!Enabled) NormalEffectAccess.Cleanup("DisposeConnection",PostgresAccessRoute.Of(connection),connection.Close); else Observe("connection.close", null, ()=>NormalEffectAccess.Cleanup("DisposeConnection",PostgresAccessRoute.Of(connection),connection.Close)); }

    public static ValueTask<NpgsqlTransaction> BeginInstrumentedTransactionAsync(this NpgsqlConnection connection, CancellationToken cancellationToken = default)
        => BeginInstrumentedTransactionAsync(connection, IsolationLevel.Unspecified, cancellationToken);
    public static ValueTask<NpgsqlTransaction> BeginInstrumentedTransactionAsync(this NpgsqlConnection connection, IsolationLevel isolation, CancellationToken cancellationToken = default)
        => !Enabled ? NormalEffectAccess.InvokeAsync("postgres-application",PostgresAccessRoute.Of(connection),"write",()=>connection.BeginTransactionAsync(isolation, cancellationToken)) : BeginObservedAsync(connection, isolation, cancellationToken);
    static async ValueTask<NpgsqlTransaction> BeginObservedAsync(NpgsqlConnection connection, IsolationLevel isolation, CancellationToken cancellationToken)
    {
        using var scope = new Operation("transaction.begin", null);
        try
        {
            var transaction = await NormalEffectAccess.InvokeAsync("postgres-application",PostgresAccessRoute.Of(connection),"write",()=>connection.BeginTransactionAsync(isolation, cancellationToken)).ConfigureAwait(false);
            scope.Transaction(transaction); return transaction;
        }
        catch (Exception error) { scope.Failed(error); throw; }
    }
    public static NpgsqlTransaction BeginInstrumentedTransaction(this NpgsqlConnection connection, IsolationLevel isolation = IsolationLevel.Unspecified)
    {
        if (!Enabled) return NormalEffectAccess.Run("postgres-application",PostgresAccessRoute.Of(connection),"write",()=>connection.BeginTransaction(isolation));
        using var scope = new Operation("transaction.begin", null);
        try { var transaction = NormalEffectAccess.Run("postgres-application",PostgresAccessRoute.Of(connection),"write",()=>connection.BeginTransaction(isolation)); scope.Transaction(transaction); return transaction; }
        catch (Exception error) { scope.Failed(error); throw; }
    }
    public static Task CommitInstrumentedAsync(this NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
        => !Enabled ? NormalEffectAccess.RunAsync("postgres-application",PostgresAccessRoute.Of(transaction),"write",()=>transaction.CommitAsync(cancellationToken)) : ObserveAsync("transaction.commit", transaction, () => NormalEffectAccess.RunAsync("postgres-application",PostgresAccessRoute.Of(transaction),"write",()=>transaction.CommitAsync(cancellationToken)));
    public static void CommitInstrumented(this NpgsqlTransaction transaction)
    { if (!Enabled) NormalEffectAccess.Run("postgres-application",PostgresAccessRoute.Of(transaction),"write",()=>transaction.Commit()); else Observe("transaction.commit", transaction, ()=>NormalEffectAccess.Run("postgres-application",PostgresAccessRoute.Of(transaction),"write",transaction.Commit)); }
    public static Task RollbackInstrumentedAsync(this NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
        => !Enabled ? NormalEffectAccess.CleanupAsync("Rollback",PostgresAccessRoute.Of(transaction),()=>transaction.RollbackAsync(cancellationToken)) : ObserveAsync("transaction.rollback", transaction, () => NormalEffectAccess.CleanupAsync("Rollback",PostgresAccessRoute.Of(transaction),()=>transaction.RollbackAsync(cancellationToken)));
    public static void RollbackInstrumented(this NpgsqlTransaction transaction)
    { if (!Enabled) NormalEffectAccess.Cleanup("Rollback",PostgresAccessRoute.Of(transaction),()=>transaction.Rollback()); else Observe("transaction.rollback", transaction, ()=>NormalEffectAccess.Cleanup("Rollback",PostgresAccessRoute.Of(transaction),transaction.Rollback)); }

    /// <summary>Includes provider disposal and possible implicit rollback; returns pooled connections unchanged.</summary>
    public static Disposal TrackDisposal(this NpgsqlTransaction? transaction) => new(transaction, null);
    public static Disposal TrackDisposal(this NpgsqlConnection? connection) => new(null, connection);
    public readonly struct Disposal(NpgsqlTransaction? transaction, NpgsqlConnection? connection) : IAsyncDisposable, IDisposable
    {
        public void Dispose()
        {
            var ownedTransaction=transaction;var ownedConnection=connection;
            if (ownedTransaction is not null) { if (!Enabled) NormalEffectAccess.Cleanup("DisposeTransaction",PostgresAccessRoute.Of(ownedTransaction),ownedTransaction.Dispose); else Observe("transaction.dispose", ownedTransaction, ()=>NormalEffectAccess.Cleanup("DisposeTransaction",PostgresAccessRoute.Of(ownedTransaction),ownedTransaction.Dispose)); }
            else if (ownedConnection is not null) { if (!Enabled) NormalEffectAccess.Cleanup("DisposeConnection",PostgresAccessRoute.Of(ownedConnection),ownedConnection.Dispose); else Observe("connection.dispose", null, ()=>NormalEffectAccess.Cleanup("DisposeConnection",PostgresAccessRoute.Of(ownedConnection),ownedConnection.Dispose)); }
        }
        public ValueTask DisposeAsync()
        {
            var ownedTransaction = transaction; var ownedConnection = connection;
            if (ownedTransaction is not null) return !Enabled ? new ValueTask(NormalEffectAccess.CleanupAsync("DisposeTransaction",PostgresAccessRoute.Of(ownedTransaction),()=>ownedTransaction.DisposeAsync().AsTask()))
                : new(ObserveAsync("transaction.dispose", ownedTransaction, () => new ValueTask(NormalEffectAccess.CleanupAsync("DisposeTransaction",PostgresAccessRoute.Of(ownedTransaction),()=>ownedTransaction.DisposeAsync().AsTask())).AsTask()));
            if (ownedConnection is not null) return !Enabled ? new ValueTask(NormalEffectAccess.CleanupAsync("DisposeConnection",PostgresAccessRoute.Of(ownedConnection),()=>ownedConnection.DisposeAsync().AsTask()))
                : new(ObserveAsync("connection.dispose", null, () => new ValueTask(NormalEffectAccess.CleanupAsync("DisposeConnection",PostgresAccessRoute.Of(ownedConnection),()=>ownedConnection.DisposeAsync().AsTask())).AsTask()));
            return ValueTask.CompletedTask;
        }
    }
    static async Task ObserveAsync(string operation, NpgsqlTransaction? transaction, Func<Task> action)
    {
        using var scope = new Operation(operation, transaction);
        try
        {
            await action().ConfigureAwait(false);
            if (transaction is not null && operation is "transaction.commit" or "transaction.rollback") scope.Confirmed(transaction);
        }
        catch (Exception error) { scope.Failed(error); throw; }
    }
    static void Observe(string operation, NpgsqlTransaction? transaction, Action action)
    {
        using var scope = new Operation(operation, transaction);
        try
        {
            action();
            if (transaction is not null && operation is "transaction.commit" or "transaction.rollback") scope.Confirmed(transaction);
        }
        catch (Exception error) { scope.Failed(error); throw; }
    }
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Optional telemetry observers must never change a confirmed provider result or prevent a provider operation.")]
    sealed class Operation : IDisposable
    {
        readonly string operation;
        readonly long started = Stopwatch.GetTimestamp();
        readonly Activity? parent = Activity.Current;
        Activity? activity;
        string outcome = "completed";
        public Operation(string operation, NpgsqlTransaction? transaction)
        {
            this.operation = operation;
            try
            {
                activity = Source.StartActivity("postgresql." + operation, ActivityKind.Client);
                activity?.SetTag("db.system.name", "postgresql"); activity?.SetTag("db.operation.name", operation);
                if (transaction is not null) Transaction(transaction);
            }
            catch { Activity.Current = parent; /* Tracing is not a persistence prerequisite. */ }
        }
        public void Transaction(NpgsqlTransaction transaction)
        {
            try
            {
                // Npgsql can reuse the same transaction object for a later BEGIN.
                // Correlation belongs to the logical transaction, not the pooled object.
                if (operation == "transaction.begin") Transactions.Remove(transaction);
                var identity = Transactions.GetValue(transaction, static _ => new());
                activity?.SetTag("ifm.transaction.id", identity.Id);
                if (operation == "transaction.dispose") activity?.SetTag("ifm.transaction.explicit_completion_confirmed", identity.Confirmed);
            }
            catch { /* Observer failure must not hide a successfully started transaction. */ }
        }
        public void Confirmed(NpgsqlTransaction transaction)
        {
            outcome = operation == "transaction.commit" ? "committed" : "rolled_back";
            try { Transactions.GetValue(transaction, static _ => new()).Confirmed = true; }
            catch { /* A confirmed provider result must remain successful. */ }
        }
        public void Failed(Exception error)
        {
            outcome = operation == "transaction.commit" && error is not PostgresException ? "unconfirmed"
                : error is OperationCanceledException ? "cancelled" : "failed";
            try { activity?.SetStatus(ActivityStatusCode.Error); activity?.SetTag("error.type", error.GetType().FullName); }
            catch { /* Preserve the provider exception. */ }
        }
        public void Dispose()
        {
            try
            {
                activity?.SetTag("ifm.postgres.outcome", outcome);
                var operationTag = new KeyValuePair<string, object?>("operation", operation);
                var outcomeTag = new KeyValuePair<string, object?>("outcome", outcome);
                Duration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds, operationTag, outcomeTag);
                Completed.Add(1, operationTag, outcomeTag);
            }
            catch { /* Metrics cannot invalidate a confirmed commit. */ }
            finally { try { activity?.Dispose(); } catch { Activity.Current = parent; /* Observer cleanup is optional. */ } }
        }
    }
}
