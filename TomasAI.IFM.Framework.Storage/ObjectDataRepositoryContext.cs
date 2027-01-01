using System.Data;
using Microsoft.Extensions.Logging;

namespace TomasAI.IFM.Framework.Storage;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S1939", Justification = "Preserves the existing externally referenced identity and named API contract.")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1012", Justification = "Preserves the existing public construction contract.")]
public abstract class ObjectDataRepositoryContext : IObjectRepositoryContext, IDisposable
{
    readonly IObjectRepository _db;
    List<object>? _parameterValues;
    IParameterValueSource? _parameterValueSource;
    readonly IObjectRepositoryProvider _provider;
    readonly bool _useTransaction;
    readonly int _commandTimeout;

    /// <summary>
    /// create repository context
    /// </summary>
    /// <param name="db"></param>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S6672", Justification = "Shared DbProvider logger category is supplied by the existing repository DI contract.")]
    protected ObjectDataRepositoryContext(
        IObjectRepository db,
        ILogger<DbProvider> logger,
        string commandName = "")
    {
        if (db == null)
            throw new ArgumentException("ObjectDataRepositoryContext: base repository parameter is empty",nameof(db));
        db = db is IScopedObjectRepository scoped ? scoped.CaptureRepository() : db;
        _db = db;
        CommandName = commandName;
        _useTransaction = true;
        _commandTimeout = -1;
        _provider = ObjectDataRepositoryProvider.Create(db.ProviderName, this, logger)!;
        if (_provider == null)
            throw new ArgumentException($"ObjectDataRepositoryContext: unable to create Db Provider: {db.ProviderName}",nameof(db));

    }

    /// <summary>
    /// override in derived class to set command type to stored procedure or command text
    /// </summary>
    /// <param name="cmd"></param>
    public abstract void SetCommand(IDbCommand cmd);
    public abstract CommandType GetCommandType();
    public abstract string GetCommandText();
    public abstract string GetParameterName(string parameterName);
    public List<object> ParameterValues
    {
        get
        {
            if (_parameterValues is not null)
                return _parameterValues;

            _parameterValues = _parameterValueSource is null
                ? []
                : [.. _parameterValueSource.Read()];
            _parameterValueSource = null;
            return _parameterValues;
        }
    }

    internal int? ParameterValueCount
    {
        get
        {
            if (_parameterValues is not null)
                return _parameterValues.Count;
            if (_parameterValueSource is not null)
                return _parameterValueSource.Count;
            return 0;
        }
    }
    internal bool HasDeferredParameterValues => _parameterValueSource is not null;
    internal IIndexedParameterValueSource? IndexedParameterValues
        => _parameterValueSource as IIndexedParameterValueSource;

    internal IEnumerable<object> ReadParameterValues()
        => _parameterValues ?? _parameterValueSource?.Read() ?? [];
    public bool UseTransaction => _useTransaction;
    public int CommandTimeout => _commandTimeout;
    public IObjectRepository Repository => _db;

    public string CommandName { get; }
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1721", Justification = "Preserves the repository interface property and method contract.")]
    public string CommandText => GetCommandText();
    public string CommandLogText =>
        $"command name: {CommandName}{Environment.NewLine}{CommandText}";

    /// <summary>
    /// set stored procedure parameters
    /// </summary>
    /// <returns></returns>
    public IObjectRepositoryContext SetParameters(object parameterValue = default!)
    {
        _parameterValueSource = null;
        ParameterValues.Clear();
        if (parameterValue is null)
            throw new ArgumentException("ObjectDataRepositoryContext.SetParameters: must set parameter value to parameter type ",nameof(parameterValue));
        ParameterValues.Add(parameterValue);
        return this;
    }

    public IObjectRepositoryContext SetParameters<TParam>(in TParam parameterValue) where TParam : struct, IBindValue
    {
        _parameterValueSource = null;
        ParameterValues.Clear();
        ParameterValues.Add(parameterValue.Bind());
        return this;
    }

    public IObjectRepositoryContext SetParameters<TParam>(TParam[] parameterValues)
        where TParam : struct, IBindValue
    {
        ArgumentNullException.ThrowIfNull(parameterValues);
        _parameterValues = null;
        _parameterValueSource = new IndexedParameterValueSource<TParam>(parameterValues);
        return this;
    }

    public IObjectRepositoryContext SetParameters<TParam>(IReadOnlyList<TParam> parameterValues)
        where TParam : struct, IBindValue
    {
        ArgumentNullException.ThrowIfNull(parameterValues);
        _parameterValues = null;
        _parameterValueSource = new IndexedParameterValueSource<TParam>(parameterValues);
        return this;
    }

    public IObjectRepositoryContext SetParameters<TParam>(IEnumerable<TParam> parameterValues)
    {
        if (parameterValues is null) throw new ArgumentException("ObjectDataRepositoryContext.SetParameters<TParam>: must set parameter values to parameter type ",nameof(parameterValues));
        _parameterValues = null;
        _parameterValueSource = new ParameterValueSource<TParam>(parameterValues);
        return this;
    }

    /// <summary>
    /// Streams query results asynchronously using an ordinal record mapper.
    /// The provider owns its database resources until enumeration completes or the enumerator is disposed.
    /// </summary>
    public IAsyncEnumerable<TResult> ExecuteStreamAsync<TResult>(
        Func<IObjectDataRecord, TResult> dataMapper,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dataMapper);
        return _provider.StreamObjectsAsync(this, dataMapper, cancellationToken);
    }

    /// <summary>
    /// Executes the query asynchronously and maps the results to a collection using an <see cref="IObjectDataRecord"/> mapper.
    /// </summary>
    public Task<QueryPage<TResult>> ExecutePageAsync<TResult>(Func<IObjectDataRecord, TResult> mapper,
        int pageSize, byte[]? pagingState = null, CancellationToken cancellationToken = default)
        => _provider.GetPageAsync(this, mapper, pageSize, pagingState, cancellationToken);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "Preserves the existing concrete named-argument API.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserves the existing concrete named-argument API.")]
    public Task<ICollection<TResult>> ExecuteQueryAsync<TResult>(Func<IObjectDataRecord, TResult> dataReaderMapper)
        => _provider.GetObjectsAsync(this, dataReaderMapper);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "Preserves the existing concrete named-argument API.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserves the existing concrete named-argument API.")]
    public Task<ICollection<TResult>> ExecuteQueryAsync<TResult>(
        Func<IObjectDataRecord, TResult> dataReaderMapper,
        CancellationToken cancellationToken)
        => _provider.GetObjectsAsync(this, dataReaderMapper, cancellationToken);

    /// <summary>
    /// Executes the query asynchronously and maps the results to a pooled, read-only buffer using an <see cref="IObjectDataRecord"/> mapper.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "Preserves the existing concrete named-argument API.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserves the existing concrete named-argument API.")]
    public Task<IReadOnlyList<TResult>> ExecuteQueryImmutableAsync<TResult>(Func<IObjectDataRecord, TResult> dataReaderMapper) where TResult : struct
        => _provider.GetImmutableObjectsAsync(this, dataReaderMapper);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1725", Justification = "Preserves the existing concrete named-argument API.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S927", Justification = "Preserves the existing concrete named-argument API.")]
    public Task<IReadOnlyList<TResult>> ExecuteQueryImmutableAsync<TResult>(
        Func<IObjectDataRecord, TResult> dataReaderMapper,
        CancellationToken cancellationToken)
        where TResult : struct
        => _provider.GetImmutableObjectsAsync(this, dataReaderMapper, cancellationToken);

    public ValueTask ExecuteMapReduceAsync<TResult>(Func<IObjectDataRecord, TResult> mapper, Action<IEnumerable<TResult>> reducer)
    {
        ArgumentNullException.ThrowIfNull(mapper);
        ArgumentNullException.ThrowIfNull(reducer);
        return _provider.ExecuteMapReduceAsync(this, mapper, reducer);
    }

    public ValueTask ExecuteMapReduceAsync<TResult>(
        Func<IObjectDataRecord, TResult> mapper,
        Action<IEnumerable<TResult>> reducer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mapper);
        ArgumentNullException.ThrowIfNull(reducer);
        return _provider.ExecuteMapReduceAsync(this, mapper, reducer, cancellationToken);
    }

    /// <summary>
    /// Executes the query and maps the first row to a single object using an <see cref="IObjectDataRecord"/> mapper.
    /// </summary>
    public Task<TResult?> ExecuteSingleAsync<TResult>(Func<IObjectDataRecord, TResult> dataReaderMapper)
        => _provider.GetObjectAsync(this, dataReaderMapper);

    public Task<TResult?> ExecuteSingleAsync<TResult>(
        Func<IObjectDataRecord, TResult> dataReaderMapper,
        CancellationToken cancellationToken)
        => _provider.GetObjectAsync(this, dataReaderMapper, cancellationToken);

    /// <summary>
    /// Executes a scalar query asynchronously and maps the result using an <see cref="IObjectDataRecord"/> mapper.
    /// </summary>
    public Task<TResult> ExecuteScalarAsync<TResult>(Func<IObjectDataRecord, TResult> dataReaderMapper) where TResult : struct
      => _provider.GetScalarAsync(this, dataReaderMapper);

    public Task<TResult> ExecuteScalarAsync<TResult>(
        Func<IObjectDataRecord, TResult> dataReaderMapper,
        CancellationToken cancellationToken)
        where TResult : struct
        => _provider.GetScalarAsync(this, dataReaderMapper, cancellationToken);

    /// <summary>
    /// execute command stored procedure asynchronpusly
    /// </summary>
    /// <param name="onInfoMessage"></param>
    /// <returns></returns>
    public Task<long[]> ExecuteCommandAsync(Action<string> onInfoMessage = null!)
        => _provider.ExecuteCommandAsync(this, onInfoMessage);

    /// <summary>
    /// Executes a command while allowing the caller to stop scheduling/waiting for provider work.
    /// A provider whose driver does not support cancellation may still finish already-issued requests.
    /// </summary>
    public Task<long[]> ExecuteCommandAsync(CancellationToken cancellationToken, Action<string> onInfoMessage = null!)
        => _provider.ExecuteCommandAsync(this, cancellationToken, onInfoMessage);

    /// <summary>
    /// return execution command parameters
    /// </summary>
    /// <returns></returns>

    public object QueueCommand()
        => _provider.QueueCommand(CommandName, GetCommandText(), GetCommandType(), ParameterValues);

    /// <summary>
    /// execute list of command stored procedure 
    /// </summary>
    /// <returns></returns>
    public Task ExecuteQueuedCommandsAsync(List<object> queuedCommands, bool useTransaction = false)
        => _provider.ExecuteQueuedCommandsAsync(queuedCommands, useTransaction);

    public Task ExecuteQueuedCommandsAsync(
        List<object> queuedCommands,
        bool useTransaction,
        CancellationToken cancellationToken)
        => _provider.ExecuteQueuedCommandsAsync(queuedCommands, useTransaction, cancellationToken);

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing) return;
        if (_parameterValues is not null)
        {
            _parameterValues.Clear();
            _parameterValues = null;
        }
        _parameterValueSource = null;

    }


}
