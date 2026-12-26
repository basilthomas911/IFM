using TomasAI.IFM.Application.Backtesting.CaseAccess;
using System.Data.Common;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using System.Data;
using System.Runtime.CompilerServices;
using TomasAI.IFM.Shared.Exceptions;

namespace TomasAI.IFM.Framework.Storage.Postgres;

public class PostgresObjectDataRepositoryProvider : IObjectRepositoryProvider
{
    const string ProviderTypeName = "PostgresObjectDataRepositoryProvider";
    readonly IObjectRepositoryContext _ctx;
    readonly PostgresBulkWriteOptions _bulkWriteOptions;
    readonly object _connectionIdentity;

    /// <summary>
    /// create postgres object data repository provider 
    /// </summary>
    /// <param name="ctx"></param>
    public PostgresObjectDataRepositoryProvider(IObjectRepositoryContext ctx, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        _ctx = ctx;
        _bulkWriteOptions = PostgresBulkWriteOptions.FromEnvironment();
        _connectionIdentity = RepositoryConnectionIdentity.Get(ctx.Repository);
    }

    /// <summary>
    /// execute command 
    /// </summary>
    /// <returns></returns>
    public Task<long[]> ExecuteCommandAsync(IObjectRepositoryContext ctx, Action<string> onInfoMessage = null)
        => ExecuteCommandAsync(ctx, CancellationToken.None, onInfoMessage);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "Validation and persistence orchestration remain together to preserve execution ordering.")]
    public async Task<long[]> ExecuteCommandAsync(
        IObjectRepositoryContext ctx,
        CancellationToken cancellationToken,
        Action<string> onInfoMessage = null)
    {
        var (commandText, commandType) = GetCommandDefinition(ctx);
        IEnumerator<object>? enumerator = null;
        var hasFirst = false;
        object? first = null;
        var hasSecond = false;
        object? second = null;
        NpgsqlConnection? ownedConnection = null;
        NpgsqlTransaction? ownedTransaction = null;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parameterValues = ctx is ObjectDataRepositoryContext repositoryContext
                ? repositoryContext.ReadParameterValues()
                : ctx.ParameterValues;
            enumerator = parameterValues.GetEnumerator();
            hasFirst = enumerator.MoveNext();
            first = hasFirst ? enumerator.Current : null;
            hasSecond = hasFirst && enumerator.MoveNext();
            second = hasSecond ? enumerator.Current : null;

            var ambientCommand = ctx.Repository.InTransaction() as NpgsqlCommand;
            await using var ambientCommandDisposal = new NullableAsyncDisposable(ambientCommand).ConfigureAwait(false);
            if (ambientCommand is not null)
            {
                return await ExecuteCoreAsync(
                    ambientCommand.Connection!,
                    ambientCommand.Transaction,
                    hasFirst,
                    first,
                    hasSecond,
                    second).ConfigureAwait(false);
            }

            ownedConnection = ctx.Repository.CreateConnection()
                .As<NpgsqlConnection>(ctx.Repository.ConnectionString);
            await ownedConnection.OpenInstrumentedAsync(cancellationToken).ConfigureAwait(false);

            // A single PostgreSQL statement is already atomic. Use an explicit transaction only when
            // several parameter payloads must retain the context's all-or-nothing contract.
            if (hasSecond && ctx.UseTransaction)
                ownedTransaction = await ownedConnection.BeginInstrumentedTransactionAsync(cancellationToken).ConfigureAwait(false);

            var result = await ExecuteCoreAsync(
                ownedConnection,
                ownedTransaction,
                hasFirst,
                first,
                hasSecond,
                second).ConfigureAwait(false);
            if (ownedTransaction is not null)
                await ownedTransaction.CommitInstrumentedAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (ownedTransaction is not null)
                await TryRollbackAsync(ownedTransaction).ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            if (ownedTransaction is not null)
                await TryRollbackAsync(ownedTransaction).ConfigureAwait(false);
            throw new StorageException(
                $"{ProviderTypeName}.ExecuteCommandAsync: {ctx.CommandLogText} {ex.Message}",
                ex);
        }
        finally
        {
            enumerator?.Dispose();
            if (ownedTransaction is not null)
                await ownedTransaction.DisposeAsync().ConfigureAwait(false);
            if (ownedConnection is not null)
                await ownedConnection.TrackDisposal().DisposeAsync().ConfigureAwait(false);
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "Validation and persistence orchestration remain together to preserve execution ordering.")]
        async Task<long[]> ExecuteCoreAsync(
            NpgsqlConnection connection,
            NpgsqlTransaction? transaction,
            bool hasFirstValue,
            object? firstValue,
            bool hasSecondValue,
            object? secondValue)
        {
            if (!hasFirstValue)
                return [await ExecuteSingleAsync(connection, transaction, null, false).ConfigureAwait(false)];
            if (!hasSecondValue)
                return [await ExecuteSingleAsync(connection, transaction, firstValue, true).ConfigureAwait(false)];

            var knownCount = ctx is ObjectDataRepositoryContext objectContext
                ? objectContext.ParameterValueCount
                : null;
            var affectedRows = knownCount is > 0
                ? new List<long>(knownCount.Value)
                : new List<long>();
            using var values = ReadValues().GetEnumerator();
            var hasValue = values.MoveNext();
            var executed = false;
            while (hasValue)
            {
                var batch = new NpgsqlBatch(connection, transaction);
                await using var batchDisposal = batch.ConfigureAwait(false);
                if (ctx.CommandTimeout > 0)
                    batch.Timeout = ctx.CommandTimeout;

                for (var index = 0; index < _bulkWriteOptions.BatchSize && hasValue; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var parameters = GetParameterArray(values.Current);
                    cancellationToken.ThrowIfCancellationRequested();
                    hasValue = values.MoveNext();
                    if (parameters is null)
                        continue;

                    var batchCommand = new NpgsqlBatchCommand(commandText)
                    {
                        CommandType = commandType
                    };
                    foreach (var parameter in parameters)
                        batchCommand.Parameters.Add(parameter);
                    AddStoredProcedureReturnParameter(batchCommand.Parameters, batchCommand.CommandType);
                    batch.BatchCommands.Add(batchCommand);
                }

                if (batch.BatchCommands.Count == 0)
                    continue;

                if (commandType == CommandType.Text)
                    await NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(batch.Connection!),"write",()=>batch.PrepareAsync(cancellationToken)).ConfigureAwait(false);
                await NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(batch.Connection!),"write",()=>batch.ExecuteNonQueryAsync(cancellationToken)).ConfigureAwait(false);
                foreach (var batchCommand in batch.BatchCommands)
                    affectedRows.Add(batchCommand.RecordsAffected);
                executed = true;
            }

            if (!executed)
                affectedRows.Add(await ExecuteSingleAsync(connection, transaction, null, false).ConfigureAwait(false));
            return [.. affectedRows];

            IEnumerable<object?> ReadValues()
            {
                yield return firstValue;
                yield return secondValue;
                while (enumerator!.MoveNext())
                    yield return enumerator.Current;
            }
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA2100", Justification = "Repository infrastructure executes caller-defined SQL templates with values supplied through bound command parameters; identifiers are trusted schema definitions.")]
        async Task<long> ExecuteSingleAsync(
            NpgsqlConnection connection,
            NpgsqlTransaction? transaction,
            object? parameterValue,
            bool hasParameterValue)
        {
            var command = connection.CreateCommand();
            await using var commandDisposal = command.ConfigureAwait(false);
            command.Transaction = transaction;
            if (ctx.CommandTimeout > 0)
                command.CommandTimeout = ctx.CommandTimeout;
            ctx.SetCommand(command);
            if (command.CommandType == CommandType.StoredProcedure)
                command.CommandText = commandText;

            if (hasParameterValue)
            {
                var parameters = GetParameterArray(parameterValue);
                if (parameters is not null)
                {
                    foreach (var parameter in parameters)
                        command.Parameters.Add(parameter);
                }
            }

            AddStoredProcedureReturnParameter(command.Parameters, command.CommandType);
            await PrepareParameterizedCommandAsync(command, cancellationToken).ConfigureAwait(false);
            return await NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(command.Connection!),"write",()=>command.ExecuteNonQueryAsync(cancellationToken)).ConfigureAwait(false);
        }
    }

    internal static (string CommandText, CommandType CommandType) GetCommandDefinition(
        IObjectRepositoryContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        string commandText;
        CommandType commandType;
        if (ctx is ObjectDataRepositoryContext objectContext)
        {
            commandText = ctx.CommandText;
            commandType = objectContext.GetCommandType();
        }
        else
        {
            // IObjectRepositoryContext is a public extension point. Preserve the
            // former provider behavior by obtaining command metadata through its
            // SetCommand contract when the framework's concrete context is not used.
            using var command = new NpgsqlCommand();
            ctx.SetCommand(command);
            commandText = command.CommandText;
            commandType = command.CommandType;
        }

        if (commandType != CommandType.StoredProcedure)
            return (commandText, commandType);

        var schema = !string.IsNullOrEmpty(ctx.Repository.Schema) ? ctx.Repository.Schema : "public";
        return ($"{schema}.{commandText}", commandType);
    }

    static void AddStoredProcedureReturnParameter(
        NpgsqlParameterCollection parameters,
        CommandType commandType)
    {
        if (commandType != CommandType.StoredProcedure)
            return;

        var returnParameter = parameters.AddWithValue(NpgsqlDbType.Integer, default);
        returnParameter.Direction = ParameterDirection.Output;
    }

    /// <summary>
    /// queue command for execution
    /// </summary>
    /// <param name="commandText"></param>
    /// <param name="commandType"></param>
    /// <param name="parameterValues"></param>
    /// <exception cref="ArgumentException"></exception>
    public object QueueCommand(
        string commandName,
        string commandText,
        CommandType commandType,
        List<object> parameterValues)
    {
        ArgumentNullException.ThrowIfNull(parameterValues);
        if (string.IsNullOrWhiteSpace(commandName))
            throw new ArgumentException($"{ProviderTypeName}.QueueCommand: command name parameter is empty",nameof(commandName));
        if (string.IsNullOrWhiteSpace(commandText))
            throw new ArgumentException($"{ProviderTypeName}.QueueCommand: command text parameter is empty",nameof(commandText));
        IReadOnlyList<DbParameter[]?> dbParameters = parameterValues.Count == 0
            ? new DbParameter[]?[] { null }
            : parameterValues.Select(value => (DbParameter[]?)GetParameterArray(value)).ToArray();

        return new ObjectDataQueuedCommand(
            commandName,
            commandType,
            commandText,
            dbParameters,
            _ctx.Repository.ProviderName,
            _connectionIdentity);
    }

    /// <summary>
    /// execute list of queued commands 
    /// </summary>
    /// <returns></returns>
    public async Task ExecuteQueuedCommandsAsync(List<object> queuedCommands, bool useTransaction = false)
        => await ExecuteQueuedCommandsAsync(queuedCommands, useTransaction, CancellationToken.None).ConfigureAwait(false);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "Validation and persistence orchestration remain together to preserve execution ordering.")]
    public async Task ExecuteQueuedCommandsAsync(
        List<object> queuedCommands,
        bool useTransaction,
        CancellationToken cancellationToken)
    {
        if (queuedCommands?.Count == 0)
            throw new InvalidOperationException($"{ProviderTypeName}.ExecuteQueuedCommandsAsync: no commands have been queued for execution");
        var commandLogText = string.Empty;
        var batchCommandLogs = new Dictionary<NpgsqlBatchCommand, string>();
        var conn = _ctx.Repository.CreateConnection().As<NpgsqlConnection>(_ctx.Repository.ConnectionString);
        await using var connDisposal = conn.TrackDisposal().ConfigureAwait(false);
        await conn.OpenInstrumentedAsync(cancellationToken).ConfigureAwait(false);
        var tx = useTransaction
            ? await conn.BeginInstrumentedTransactionAsync(cancellationToken).ConfigureAwait(false)
            : null;
        await using var txDisposal = tx.TrackDisposal().ConfigureAwait(false);
        try
        {
            var batch = new NpgsqlBatch(conn, tx);
            await using var batchDisposal = batch.ConfigureAwait(false);
            if (_ctx.CommandTimeout > 0)
                batch.Timeout = _ctx.CommandTimeout;
            var prepareBatch = true;
            var hasParameterizedCommand = false;
            foreach (ObjectDataQueuedCommand queuedCommand in queuedCommands!)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (queuedCommand is null) continue;
                if (string.IsNullOrWhiteSpace(queuedCommand.CommandText))
                    throw new ArgumentException($"{ProviderTypeName}.ExecuteQueuedCommandsAsync: command text parameter is empty",nameof(queuedCommands));
                commandLogText = queuedCommand.CommandLogText;
                foreach (var parameters in queuedCommand.ParameterSets)
                {
                    var batchCommand = new NpgsqlBatchCommand(queuedCommand.CommandText)
                    {
                        CommandType = queuedCommand.CommandType
                    };
                    batchCommandLogs.Add(batchCommand, commandLogText);
                    prepareBatch &= queuedCommand.CommandType == CommandType.Text;
                    if (parameters is not null && parameters.Length > 0)
                    {
                        hasParameterizedCommand = true;
                        foreach (var spParameter in parameters)
                            batchCommand.Parameters.Add((NpgsqlParameter)spParameter);
                    }
    
                    batch.BatchCommands.Add(batchCommand);
                }
            }

            if (batch.BatchCommands.Count > 0)
            {
                if (prepareBatch && hasParameterizedCommand)
                    await NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(batch.Connection!),"write",()=>batch.PrepareAsync(cancellationToken)).ConfigureAwait(false);
                await NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(batch.Connection!),"write",()=>batch.ExecuteNonQueryAsync(cancellationToken)).ConfigureAwait(false);
            }

            if (tx is not null)
                await tx.CommitInstrumentedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (tx is not null)
                await TryRollbackAsync(tx).ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            if (tx is not null)
                await TryRollbackAsync(tx).ConfigureAwait(false);
            while (ex.InnerException != null) ex = ex.InnerException;
            if (ex is NpgsqlException { BatchCommand: not null } npgsqlException &&
                batchCommandLogs.TryGetValue(npgsqlException.BatchCommand, out var failingCommandLogText))
            {
                commandLogText = failingCommandLogText;
            }
            var errorMessage = $"{ProviderTypeName}.ExecuteQueuedCommandAsync: {commandLogText} {ex.Message}";
            throw new StorageException(errorMessage, ex);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Rollback cleanup must preserve the original database exception.")]
    static async Task TryRollbackAsync(NpgsqlTransaction transaction)
    {
        try
        {
            if (transaction.Connection is not null)
                await transaction.RollbackInstrumentedAsync().ConfigureAwait(false);
        }
        catch
        {
            // Preserve the database exception that caused the rollback attempt.
        }
    }


    /// <summary>
    /// execute bulk insert directly into sql server database
    /// </summary>
    /// <param name="tableName"></param>
    /// <param name="sourceDataReader"></param>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S2325", Justification = "Preserves the existing instance bulk-copy API.")]
    public void BulkCopy()
    {
        throw new NotSupportedException($"{ProviderTypeName}.BulkCopy: not implemented");
        
    }


    /// <summary>
    /// execute query that returns a list of objects
    /// </summary>
    /// <typeparam name="TResult"></typeparam>
    /// <returns></returns>
    public async ValueTask ExecuteMapReduceAsync<TResult>(IObjectRepositoryContext ctx, Func<IObjectDataRecord, TResult> mapper, Action<IEnumerable<TResult>> reducer)
        => await ExecuteMapReduceAsync(ctx, mapper, reducer, CancellationToken.None).ConfigureAwait(false);

    public async ValueTask ExecuteMapReduceAsync<TResult>(
        IObjectRepositoryContext ctx,
        Func<IObjectDataRecord, TResult> mapper,
        Action<IEnumerable<TResult>> reducer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(mapper);
        if (ctx.ParameterValues.Count > 1)
            throw new StorageException($"{ProviderTypeName}.ExecuteMapReduceAsync: only single parameter value accepted");
        var conn = _ctx.Repository.CreateConnection().As<NpgsqlConnection>(_ctx.Repository.ConnectionString);
        await using var connDisposal = conn.TrackDisposal().ConfigureAwait(false);
        await conn.OpenInstrumentedAsync(cancellationToken).ConfigureAwait(false);
        var cmd = conn.CreateCommand();
        await using var cmdDisposal = cmd.ConfigureAwait(false);
        ctx.SetCommand(cmd);
        SetParameters(cmd);
        await PrepareParameterizedCommandAsync(cmd, cancellationToken).ConfigureAwait(false);
        var dataReader = await NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(cmd.Connection!),"write",()=>cmd.ExecuteReaderAsync(CommandBehavior.CloseConnection, cancellationToken)).ConfigureAwait(false);
        await using var dataReaderDisposal = dataReader.ConfigureAwait(false);
        var record = new AdoNetDataRecord().SetReader(dataReader);
        reducer?.Invoke(MapReduce());

        IEnumerable<TResult> MapReduce()
        {
            while (dataReader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return mapper(record);
            }
        }
    }
    /// <summary>
    /// Converts positional C# values and neutral type hints into provider-owned parameters.
    /// </summary>
    /// <param name="value">provider bind payload</param>
    /// <returns></returns>
    static NpgsqlParameter[]? GetParameterArray(object? value)
    {
        if (value is null)
            return null;
        if (value is object?[] parameters)
            return PostgresValueBinding.CreateMany(parameters);

        throw new StorageException(
            $"{ProviderTypeName}.GetParameterArray: expected an object[] positional payload but received '{value.GetType()}'.");
    }

    static Task PrepareParameterizedCommandAsync(
        NpgsqlCommand command,
        CancellationToken cancellationToken = default)
        => command.CommandType == CommandType.Text && command.Parameters.Count > 0
            ? NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(command.Connection!),"write",()=>command.PrepareAsync(cancellationToken))
            : Task.CompletedTask;

    /// <summary>
    /// set parameter values
    /// </summary>
    /// <param name="cmd"></param>
    void SetParameters(NpgsqlCommand cmd)
    {
        cmd.Parameters.Clear();
        if (_ctx.ParameterValues.Count == 1)
        {
            var parameters = GetParameterArray(_ctx.ParameterValues[0]);
            if (parameters is not null)
                foreach (var e in parameters)
                    cmd.Parameters.Add(e);
        }
    }

    /// <summary>
    /// Asynchronously streams mapped rows while keeping the connection and reader scoped to the enumerator.
    /// Disposing the enumerator releases both resources, including when enumeration stops early.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S4456", Justification = "Async enumeration intentionally validates at enumeration start, before opening or scheduling any provider operation.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "Preserves the existing concrete named-argument API.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserves the existing concrete named-argument API.")]
    public async IAsyncEnumerable<TResult> StreamObjectsAsync<TResult>(
        IObjectRepositoryContext ctx,
        Func<IObjectDataRecord, TResult> dataMapper,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (dataMapper is null)
            throw new StorageException($"{ProviderTypeName}.StreamObjectsAsync: dataMapper parameter is null");
        if (ctx.ParameterValues.Count > 1)
            throw new StorageException($"{ProviderTypeName}.StreamObjectsAsync: only single parameter value accepted");

        cancellationToken.ThrowIfCancellationRequested();
        var conn = _ctx.Repository.CreateConnection().As<NpgsqlConnection>(_ctx.Repository.ConnectionString);
        await using var connDisposal = conn.TrackDisposal().ConfigureAwait(false);
        await conn.OpenInstrumentedAsync(cancellationToken).ConfigureAwait(false);
        var cmd = conn.CreateCommand();
        await using var cmdDisposal = cmd.ConfigureAwait(false);
        ctx.SetCommand(cmd);
        SetParameters(cmd);
        await PrepareParameterizedCommandAsync(cmd, cancellationToken).ConfigureAwait(false);
        var dataReader = await NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(cmd.Connection!),"write",()=>cmd.ExecuteReaderAsync(
            CommandBehavior.CloseConnection,
            cancellationToken)).ConfigureAwait(false);
        await using var dataReaderDisposal = dataReader.ConfigureAwait(false);
        var record = new AdoNetDataRecord().SetReader(dataReader);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await dataReader.ReadAsync(cancellationToken).ConfigureAwait(false))
                yield break;

            yield return dataMapper(record);
        }
    }

    /// <summary>
    /// Executes a query asynchronously and maps the results to a collection using an <see cref="IObjectDataRecord"/>
    /// mapper, eliminating intermediate <c>object[]</c> allocation and value-type boxing.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "Preserves the existing concrete named-argument API.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserves the existing concrete named-argument API.")]
    public async Task<ICollection<TResult>> GetObjectsAsync<TResult>(IObjectRepositoryContext ctx, Func<IObjectDataRecord, TResult> dataMapper)
        => await GetObjectsAsync(ctx, dataMapper, CancellationToken.None).ConfigureAwait(false);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "Preserves the existing concrete named-argument API.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserves the existing concrete named-argument API.")]
    public async Task<ICollection<TResult>> GetObjectsAsync<TResult>(
        IObjectRepositoryContext ctx,
        Func<IObjectDataRecord, TResult> dataMapper,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (dataMapper is null)
            throw new StorageException($"{ProviderTypeName}.GetObjectsAsync: dataMapper parameter is null");
        if (ctx.ParameterValues.Count > 1)
            throw new StorageException($"{ProviderTypeName}.GetObjectsAsync: only single parameter value accepted");
        var conn = _ctx.Repository.CreateConnection().As<NpgsqlConnection>(_ctx.Repository.ConnectionString);
        await using var connDisposal = conn.TrackDisposal().ConfigureAwait(false);
        await conn.OpenInstrumentedAsync(cancellationToken).ConfigureAwait(false);
        var cmd = conn.CreateCommand();
        await using var cmdDisposal = cmd.ConfigureAwait(false);
        ctx.SetCommand(cmd);
        SetParameters(cmd);
        await PrepareParameterizedCommandAsync(cmd, cancellationToken).ConfigureAwait(false);
        var dataReader = await NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(cmd.Connection!),"write",()=>cmd.ExecuteReaderAsync(CommandBehavior.CloseConnection, cancellationToken)).ConfigureAwait(false);
        await using var dataReaderDisposal = dataReader.ConfigureAwait(false);
        var record = new AdoNetDataRecord().SetReader(dataReader);
        List<TResult> resultSet = [];
        while (await dataReader.ReadAsync(cancellationToken).ConfigureAwait(false))
            resultSet.Add(dataMapper(record));
        return resultSet;
    }

    /// <summary>
    /// Executes a query asynchronously and maps the results to a read-only list using an <see cref="IObjectDataRecord"/>
    /// mapper, returning an immutable collection of value types.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "Preserves the existing concrete named-argument API.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserves the existing concrete named-argument API.")]
    public async Task<IReadOnlyList<TResult>> GetImmutableObjectsAsync<TResult>(IObjectRepositoryContext ctx, Func<IObjectDataRecord, TResult> dataMapper) where TResult : struct
        => await GetImmutableObjectsAsync(ctx, dataMapper, CancellationToken.None).ConfigureAwait(false);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "Preserves the existing concrete named-argument API.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserves the existing concrete named-argument API.")]
    public async Task<IReadOnlyList<TResult>> GetImmutableObjectsAsync<TResult>(
        IObjectRepositoryContext ctx,
        Func<IObjectDataRecord, TResult> dataMapper,
        CancellationToken cancellationToken)
        where TResult : struct
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (dataMapper is null)
            throw new StorageException($"{ProviderTypeName}.GetImmutableObjectsAsync: dataMapper parameter is null");
        if (ctx.ParameterValues.Count > 1)
            throw new StorageException($"{ProviderTypeName}.GetImmutableObjectsAsync: only single parameter value accepted");
        var conn = _ctx.Repository.CreateConnection().As<NpgsqlConnection>(_ctx.Repository.ConnectionString);
        await using var connDisposal = conn.TrackDisposal().ConfigureAwait(false);
        await conn.OpenInstrumentedAsync(cancellationToken).ConfigureAwait(false);
        var cmd = conn.CreateCommand();
        await using var cmdDisposal = cmd.ConfigureAwait(false);
        ctx.SetCommand(cmd);
        SetParameters(cmd);
        await PrepareParameterizedCommandAsync(cmd, cancellationToken).ConfigureAwait(false);
        var dataReader = await NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(cmd.Connection!),"write",()=>cmd.ExecuteReaderAsync(CommandBehavior.CloseConnection, cancellationToken)).ConfigureAwait(false);
        await using var dataReaderDisposal = dataReader.ConfigureAwait(false);
        var record = new AdoNetDataRecord().SetReader(dataReader);
        var builder = new PooledBufferBuilder<TResult>(capacity: 16);
        try
        {
            while (await dataReader.ReadAsync(cancellationToken).ConfigureAwait(false))
                builder.Add(dataMapper(record));
            // IReadOnlyList does not communicate ownership or disposal. Return an
            // application-owned exact array after using pooled memory only as the
            // temporary growth buffer.
            return builder.MoveToArray();
        }
        catch
        {
            builder.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Executes a query asynchronously and maps the first row to a single object using an
    /// <see cref="IObjectDataRecord"/> mapper.
    /// </summary>
    public async Task<TResult?> GetObjectAsync<TResult>(IObjectRepositoryContext ctx, Func<IObjectDataRecord, TResult> dataMapper)
        => await GetObjectAsync(ctx, dataMapper, CancellationToken.None).ConfigureAwait(false);

    public async Task<TResult?> GetObjectAsync<TResult>(
        IObjectRepositoryContext ctx,
        Func<IObjectDataRecord, TResult> dataMapper,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (dataMapper is null)
            throw new StorageException($"{ProviderTypeName}.GetObjectAsync: dataMapper parameter is null");
        if (_ctx.ParameterValues.Count > 1)
            throw new StorageException($"{ProviderTypeName}.GetObjectAsync: only single parameter value accepted");
        var ambientCommand = ctx.Repository.InTransaction() as NpgsqlCommand;
            await using var ambientCommandDisposal = new NullableAsyncDisposable(ambientCommand).ConfigureAwait(false);
        if (ambientCommand is not null)
            return await ReadSingleInTransactionAsync(ctx, ambientCommand, dataMapper, cancellationToken).ConfigureAwait(false);
        var conn = _ctx.Repository.CreateConnection().As<NpgsqlConnection>(_ctx.Repository.ConnectionString);
        await using var connDisposal = conn.TrackDisposal().ConfigureAwait(false);
        await conn.OpenInstrumentedAsync(cancellationToken).ConfigureAwait(false);
        var cmd = conn.CreateCommand();
        await using var cmdDisposal = cmd.ConfigureAwait(false);
        _ctx.SetCommand(cmd);
        SetParameters(cmd);
        await PrepareParameterizedCommandAsync(cmd, cancellationToken).ConfigureAwait(false);
        var dataReader = await NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(cmd.Connection!),"write",()=>cmd.ExecuteReaderAsync(CommandBehavior.CloseConnection, cancellationToken)).ConfigureAwait(false);
        await using var dataReaderDisposal = dataReader.ConfigureAwait(false);
        var record = new AdoNetDataRecord().SetReader(dataReader);
        if (await dataReader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return dataMapper(record);
        return default;
    }

    /// <summary>
    /// Executes a scalar query asynchronously and maps the result using an <see cref="IObjectDataRecord"/> mapper.
    /// </summary>
    public async Task<TScalar> GetScalarAsync<TScalar>(IObjectRepositoryContext ctx, Func<IObjectDataRecord, TScalar> dataMapper) where TScalar : struct
        => await GetScalarAsync(ctx, dataMapper, CancellationToken.None).ConfigureAwait(false);

    public async Task<TScalar> GetScalarAsync<TScalar>(
        IObjectRepositoryContext ctx,
        Func<IObjectDataRecord, TScalar> dataMapper,
        CancellationToken cancellationToken)
        where TScalar : struct
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(dataMapper);
        if (ctx.ParameterValues.Count > 1)
            throw new StorageException($"{ProviderTypeName}.GetScalarAsync: only single parameter value accepted");
        var ambientCommand = ctx.Repository.InTransaction() as NpgsqlCommand;
            await using var ambientCommandDisposal = new NullableAsyncDisposable(ambientCommand).ConfigureAwait(false);
        if (ambientCommand is not null)
            return await ReadSingleInTransactionAsync(ctx, ambientCommand, dataMapper, cancellationToken).ConfigureAwait(false);
        var conn = _ctx.Repository.CreateConnection().As<NpgsqlConnection>(ctx.Repository.ConnectionString);
        await using var connDisposal = conn.TrackDisposal().ConfigureAwait(false);
        await conn.OpenInstrumentedAsync(cancellationToken).ConfigureAwait(false);
        var cmd = conn.CreateCommand();
        await using var cmdDisposal = cmd.ConfigureAwait(false);
        ctx.SetCommand(cmd);
        SetParameters(cmd);
        await PrepareParameterizedCommandAsync(cmd, cancellationToken).ConfigureAwait(false);
        var dataReader = await NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(cmd.Connection!),"write",()=>cmd.ExecuteReaderAsync(CommandBehavior.CloseConnection, cancellationToken)).ConfigureAwait(false);
        await using var dataReaderDisposal = dataReader.ConfigureAwait(false);
        var record = new AdoNetDataRecord().SetReader(dataReader);
        if (await dataReader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return dataMapper(record);
        return default;
    }

    // INSERT ... RETURNING uses these read paths too. Opening an independent connection
    // would commit an event outside its caller's transaction and defeat rollback.
    async Task<TResult> ReadSingleInTransactionAsync<TResult>(IObjectRepositoryContext ctx, NpgsqlCommand command,
        Func<IObjectDataRecord, TResult> dataMapper, CancellationToken cancellationToken)
    {
        ctx.SetCommand(command);
        SetParameters(command);
        await PrepareParameterizedCommandAsync(command, cancellationToken).ConfigureAwait(false);
        // The owning transaction controls connection lifetime.
        var reader = await NormalEffectAccess.RunAsync("postgres-command",PostgresAccessRoute.Of(command.Connection!),"write",()=>command.ExecuteReaderAsync(cancellationToken)).ConfigureAwait(false);
        await using var readerDisposal = reader.ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? dataMapper(new AdoNetDataRecord().SetReader(reader)) : default!;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S2953", Justification = "Retains the existing provider cleanup API; operations own and dispose their resources within each call.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1822", Justification = "Preserves the existing instance/interface API used by dependency-injected callers.")]
    public void Dispose()
    {
        // Provider owns no persistent resource; each operation disposes its connection and command.
    }


}
