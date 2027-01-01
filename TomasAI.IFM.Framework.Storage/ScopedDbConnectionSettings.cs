using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Framework.Storage;

/// <summary>Opt-in explicit owner routing. Implementations must never infer a latest/active Run.</summary>
public interface IDbConnectionScopeAccessor
{
    DbConnectionScope RequireCurrent();
}

public interface IScopedDbConnectionSettings : IDbConnectionSettings
{
    DbConnectionScope RequireScope();
}

public interface IScopedDbConnectionSetting : IDbConnectionSetting
{
    DbConnectionScope RequireScope();
    IDbConnectionSetting Capture();
}

/// <summary>One immutable named connection snapshot and its Run-owned repository state.
/// Construction copies metadata only; it opens no connection and initializes no actor/schema.</summary>
public sealed class DbConnectionScope : IAsyncDisposable
{
    readonly object sync = new();
    readonly Dictionary<object, object> states = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<(string Provider, string Connection), object> identities = [];
    bool closing;
    Task? disposal;
    public DbConnectionScope(Guid runId, IDbConnectionSettings settings, IReadOnlyCollection<string> connectionNames)
        : this(runId, settings, connectionNames, null) { }
    public DbConnectionScope(Guid runId, IDbConnectionSettings settings, IReadOnlyCollection<string> connectionNames, TimeProvider? businessClock)
    {
        if (runId == Guid.Empty) throw new ArgumentException("An explicit storage owner is required.", nameof(runId));
        ArgumentNullException.ThrowIfNull(settings); ArgumentNullException.ThrowIfNull(connectionNames);
        if (connectionNames.Count == 0 || connectionNames.Distinct(StringComparer.Ordinal).Count() != connectionNames.Count)
            throw new ArgumentException("A nonempty distinct connection roster is required.", nameof(connectionNames));
        RunId = runId;
        BusinessClock = businessClock;
        var snapshot = new DbConnectionSettings();
        foreach (var name in connectionNames)
        {
            var setting = settings[name] ?? throw new InvalidDataException("STORAGE.SCOPE.CONNECTION_MISSING");
            snapshot.Add(name, setting.ConnectionString, setting.ProviderName);
        }
        Settings = new ImmutableSettings(snapshot);
    }
    public Guid RunId { get; }
    public TimeProvider? BusinessClock { get; }
    /// <summary>Only controlled replay facades need owner selection. Physical audit/
    /// watchdog clocks retain the caller's explicit policy.</summary>
    public TimeProvider? SelectBusinessClock(TimeProvider? configured)
        => configured is IMessageClockIdentity ? BusinessClock ?? configured : configured;
    public IDbConnectionSettings Settings { get; }
    public void RequireActive()
    {
        lock (sync) ObjectDisposedException.ThrowIf(closing, this);
    }
    public T GetOrCreateState<T>(object owner, Func<T> create) where T : class
    {
        ArgumentNullException.ThrowIfNull(owner); ArgumentNullException.ThrowIfNull(create);
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(closing, this);
            if (states.TryGetValue(owner, out var current)) return current as T
                ?? throw new InvalidOperationException("STORAGE.SCOPE.STATE_TYPE_MISMATCH");
            var value = create() ?? throw new InvalidOperationException("STORAGE.SCOPE.NULL_STATE");
            states.Add(owner, value); return value;
        }
    }
    internal object ConnectionIdentity(string provider, string connection)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(closing, this);
            var key = (provider, connection);
            if (!identities.TryGetValue(key, out var identity)) identities.Add(key, identity = new object());
            return identity;
        }
    }
    public ValueTask DisposeAsync()
    {
        lock (sync)
        {
            if (disposal is null || disposal.IsFaulted || disposal.IsCanceled)
            { closing = true; disposal = DisposeStatesAsync(states.Values.ToArray()); }
            return new(disposal);
        }
    }
    async Task DisposeStatesAsync(object[] owned)
    {
        List<Exception>? failures = null;
        foreach (var value in owned)
        {
            try
            {
                if (value is IAsyncDisposable asynchronous) await asynchronous.DisposeAsync().ConfigureAwait(false);
                else if (value is IDisposable synchronous) synchronous.Dispose();
            }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        if (failures is not null) throw new AggregateException("STORAGE.SCOPE.CLEANUP_UNJOINED", failures);
        lock (sync) { states.Clear(); identities.Clear(); }
    }
    sealed class ImmutableSettings(IDbConnectionSettings snapshot) : IDbConnectionSettings
    {
        public IDbConnectionSetting this[string name] => snapshot[name];
        public int Count => snapshot.Count;
        public IDbConnectionSettings Add(string name, string connection, string provider)
            => throw new NotSupportedException("STORAGE.SCOPE.IMMUTABLE_SETTINGS");
    }
}

/// <summary>Stable application settings handles. Only provider/name metadata is readable without a scope.</summary>
public sealed class ScopedDbConnectionSettings : IScopedDbConnectionSettings
{
    readonly IDbConnectionScopeAccessor accessor;
    readonly Dictionary<string, IDbConnectionSetting> roster = new(StringComparer.Ordinal);
    readonly object validationKey = new();
    public ScopedDbConnectionSettings(IDbConnectionSettings settings, IReadOnlyCollection<string> connectionNames,
        IDbConnectionScopeAccessor accessor)
    {
        ArgumentNullException.ThrowIfNull(settings); ArgumentNullException.ThrowIfNull(connectionNames); ArgumentNullException.ThrowIfNull(accessor);
        this.accessor = accessor;
        if (connectionNames.Count == 0) throw new ArgumentException("An explicit named roster is required.", nameof(connectionNames));
        foreach (var name in connectionNames)
        {
            var setting = settings[name] ?? throw new InvalidDataException("STORAGE.SCOPE.CONNECTION_MISSING");
            roster.Add(name, new ScopedSetting(this, name, setting.ProviderName));
        }
    }
    public IDbConnectionSetting this[string name] => roster.GetValueOrDefault(name)!;
    public int Count => roster.Count;
    public IDbConnectionSettings Add(string name, string connection, string provider)
        => throw new NotSupportedException("STORAGE.SCOPE.IMMUTABLE_ROSTER");
    public DbConnectionScope RequireScope()
    {
        var scope = accessor.RequireCurrent() ?? throw new InvalidOperationException("STORAGE.SCOPE.EXPLICIT_OWNER_REQUIRED");
        scope.RequireActive();
        _ = scope.GetOrCreateState(validationKey, () =>
        {
            foreach (var setting in roster.Values)
                if (scope.Settings[setting.Name] is not { } actual || actual.ProviderName != setting.ProviderName)
                    throw new InvalidDataException("STORAGE.SCOPE.ROSTER_PROVIDER_MISMATCH");
            return new object();
        });
        return scope;
    }
    sealed class ScopedSetting(ScopedDbConnectionSettings owner, string name, string provider) : IScopedDbConnectionSetting
    {
        public string Name => name;
        public string ProviderName => provider;
        public string ConnectionString => Capture().ConnectionString;
        public DbConnectionScope RequireScope() => owner.RequireScope();
        public IDbConnectionSetting Capture() => RequireScope().Settings[name];
    }
}
