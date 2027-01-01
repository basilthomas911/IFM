namespace TomasAI.IFM.Application.Backtesting.CaseAccess;

/// <summary>One immutable subject per worker process. Development with no installed guard retains normal behavior.</summary>
public static partial class NormalEffectAccess
{
    static CaseAccessSession? installed;
    static Action<string>? postgresConfigurationObserver;
    public static void InstallPostgresConfigurationObserver(Action<string> observer)
    {ArgumentNullException.ThrowIfNull(observer);if(Interlocked.CompareExchange(ref postgresConfigurationObserver,observer,null) is{} previous&&!ReferenceEquals(previous,observer))throw new CaseAccessException("ACCESS.POSTGRES.CONFIGURATION_OBSERVER_ALREADY_BOUND");}
    public static void RequirePostgresConfiguration(string actualConnectionString)=>Volatile.Read(ref postgresConfigurationObserver)?.Invoke(actualConnectionString);

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,byte> PriorOwnedFiles=new(StringComparer.OrdinalIgnoreCase);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,byte> PriorPostgresConnections=new(StringComparer.Ordinal);
    public static bool Active=>Volatile.Read(ref installed) is not null||(AppContext.TryGetSwitch("IFM.Harness.RequireEffectAudit",out var required)&&required);
    public static CaseAccessException Reject(string capability,string destination,string mode,string code)
        =>Volatile.Read(ref installed)?.Reject(capability,destination,mode,code)??new CaseAccessException(code);
    public static IDisposable? OpenPinnedRead(string capability,string path)
    {
        var session=Volatile.Read(ref installed);
        if(session is null){Require(capability,path,"read");return null;}
        return new CaseAccessFiles(session).OpenImmutableReadAsync(capability,path).GetAwaiter().GetResult();
    }
    public static void RequireNats(string route,string operation,string resource)
    {
        if(ReadOnlyCleanup.Value is{} cleanup)throw cleanup.Denied("nats-wire",route,"observe","ACCESS.CLEANUP.NATS_FORBIDDEN");
        var session=Volatile.Read(ref installed);if(session is null){Require("nats-wire",route,"observe");return;}
        session.RequireNats(route,operation,resource);
    }
    public static void Install(CaseAccessSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if(Interlocked.CompareExchange(ref installed,session,null) is {} existing&&!ReferenceEquals(existing,session))
            throw new CaseAccessException("ACCESS.NORMAL.SUBJECT_ALREADY_INSTALLED");
    }
    public static CaseAccessLease? Begin(string capability,string destination,string mode)=>BeginEffect(capability,destination,mode,CaseEffectKind.Io);
    public static CaseAccessLease? BeginExpectedEventWait(string capability,string destination,string mode)=>BeginEffect(capability,destination,mode,CaseEffectKind.ExpectedEventWait);
    static CaseAccessLease? BeginEffect(string capability,string destination,string mode,CaseEffectKind kind)
    {
        if(ReadOnlyCleanup.Value is{} cleanup)throw cleanup.Denied(capability,destination,mode,"ACCESS.CLEANUP.NONQUERY_EFFECT_FORBIDDEN");
        var current=Volatile.Read(ref installed);
        if(current is null&&AppContext.TryGetSwitch("IFM.Harness.RequireEffectAudit",out var required)&&required)
            throw new CaseAccessException("ACCESS.NORMAL.GUARD_REQUIRED");
        var result=current?.Begin(capability,destination,mode,kind);
        if(result is not null&&capability=="postgres-application"&&mode.Equals("connect",StringComparison.OrdinalIgnoreCase))PriorPostgresConnections.TryAdd(destination,0);
        if(result is not null&&capability=="owned-file"&&mode.ToLowerInvariant() is "read" or "write")PriorOwnedFiles.TryAdd(Path.GetFullPath(destination)+"|"+mode.ToLowerInvariant(),0);
        return result;
    }
    public static void Require(string capability,string destination,string mode)
    {
        if(ReadOnlyCleanup.Value is{} cleanup)throw cleanup.Denied(capability,destination,mode,"ACCESS.CLEANUP.NONQUERY_EFFECT_FORBIDDEN");
        var current=Volatile.Read(ref installed);
        if(current is null&&AppContext.TryGetSwitch("IFM.Harness.RequireEffectAudit",out var required)&&required)
            throw new CaseAccessException("ACCESS.NORMAL.GUARD_REQUIRED");
        current?.Require(capability,destination,mode);
        if(current is not null&&capability=="owned-file"&&mode.ToLowerInvariant() is "read" or "write")PriorOwnedFiles.TryAdd(Path.GetFullPath(destination)+"|"+mode.ToLowerInvariant(),0);
        if(current is not null&&capability=="postgres-application"&&mode.Equals("connect",StringComparison.OrdinalIgnoreCase))PriorPostgresConnections.TryAdd(destination,0);
    }
    public static void RunOwnedHandleCleanup(string path,string accessMode,Action effect)
    {
        var session=Volatile.Read(ref installed);if(session is null){effect();return;}
        if(!PriorOwnedFiles.ContainsKey(Path.GetFullPath(path)+"|"+accessMode.ToLowerInvariant()))throw new CaseAccessException("ACCESS.CLEANUP.UNOWNED_HANDLE");
        using var activity=session.ObserveHandleCleanup(path,accessMode);session.RetainedHandleCleanup(path,"Authorized");
        try{effect();session.RetainedHandleCleanup(path,"Observed");}catch{session.RetainedHandleCleanup(path,"Failed");throw;}
    }
    public static async ValueTask RunOwnedHandleCleanupAsync(string path,string accessMode,Func<ValueTask> effect)
    {
        var session=Volatile.Read(ref installed);if(session is null){await effect().ConfigureAwait(false);return;}
        if(!PriorOwnedFiles.ContainsKey(Path.GetFullPath(path)+"|"+accessMode.ToLowerInvariant()))throw new CaseAccessException("ACCESS.CLEANUP.UNOWNED_HANDLE");
        using var activity=session.ObserveHandleCleanup(path,accessMode);session.RetainedHandleCleanup(path,"Authorized");
        try{await effect().ConfigureAwait(false);session.RetainedHandleCleanup(path,"Observed");}catch{session.RetainedHandleCleanup(path,"Failed");throw;}
    }
    // Rollback/close is mandatory cleanup of previously authorized resources, never a new commit or business action.
    public static void Cleanup(string operation,string destination,Action action)
    {
        var session=CleanupSubject(operation,destination);using var observation=session?.ObserveCleanup(destination);session?.RetainedCleanup(destination,"Authorized");
        try{action();session?.RetainedCleanup(destination,"Observed");}catch{session?.RetainedCleanup(destination,"Failed");throw;}
    }
    public static async Task CleanupAsync(string operation,string destination,Func<Task> action)
    {
        var session=CleanupSubject(operation,destination);using var observation=session?.ObserveCleanup(destination);session?.RetainedCleanup(destination,"Authorized");
        try{await action().ConfigureAwait(false);session?.RetainedCleanup(destination,"Observed");}catch{session?.RetainedCleanup(destination,"Failed");throw;}
    }
    static CaseAccessSession? CleanupSubject(string operation,string destination)
    {
        if(operation is not("Rollback" or "DisposeTransaction" or "DisposeConnection"))throw new CaseAccessException("ACCESS.CLEANUP.OPERATION_FORBIDDEN");
        var session=Volatile.Read(ref installed);if(session is null){Require("postgres-cleanup",destination,"retire");return null;}
        if(!PriorPostgresConnections.ContainsKey(destination))throw new CaseAccessException("ACCESS.CLEANUP.UNOWNED_TARGET");return session;
    }
    public static T Run<T>(string capability,string destination,string mode,Func<T> effect)
    {using var guard=Begin(capability,destination,mode);guard?.Fence();var value=effect();guard?.Complete();return value;}
    public static void Run(string capability,string destination,string mode,Action effect)
    {using var guard=Begin(capability,destination,mode);guard?.Fence();effect();guard?.Complete();}
    public static async Task<T> RunAsync<T>(string capability,string destination,string mode,Func<Task<T>> effect)
    {using var guard=Begin(capability,destination,mode);guard?.Fence();var value=await effect().ConfigureAwait(false);guard?.Complete();return value;}
    public static async Task RunAsync(string capability,string destination,string mode,Func<Task> effect)
    {using var guard=Begin(capability,destination,mode);guard?.Fence();await effect().ConfigureAwait(false);guard?.Complete();}
    public static async ValueTask<T> InvokeAsync<T>(string capability,string destination,string mode,Func<ValueTask<T>> effect)
    {using var guard=Begin(capability,destination,mode);guard?.Fence();var value=await effect().ConfigureAwait(false);guard?.Complete();return value;}
    public static async ValueTask InvokeAsync(string capability,string destination,string mode,Func<ValueTask> effect)
    {using var guard=Begin(capability,destination,mode);guard?.Fence();await effect().ConfigureAwait(false);guard?.Complete();}
}
