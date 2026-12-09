using System.Runtime.CompilerServices;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Shared.EventModelActor;

/// <summary>Process-local bootstrap and Application-owned activation, scoped to one supervisor.</summary>
public sealed class ActorSystemBootstrap
{
    static readonly ConditionalWeakTable<IActorSupervisor, ActorSystemBootstrap> Instances = new();
    static readonly AsyncLocal<ActorSystemBootstrap?> Initialization = new();
    public static ActorSystemBootstrap? Initializing => Initialization.Value;
    readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource business = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource startup = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly HashSet<string> startupActors = new(StringComparer.Ordinal);
    readonly Dictionary<string, HashSet<string>> preparationCommands = new(StringComparer.Ordinal);
    readonly Dictionary<object, (int Order, Func<CancellationToken, ValueTask> Start, string? Actor)> participants = new();
    readonly Dictionary<ActorMailboxId, TaskCompletionSource> actorActivation = new();
    readonly HashSet<ActorMailboxId> stoppedBeforeActivation = new();
    readonly SemaphoreSlim activation = new(1, 1);
    bool enabled;
    bool active;
    bool startupActive;
    public bool BusinessIsActive => business.Task.IsCompletedSuccessfully;
    public void ConfigureStartupActors(IEnumerable<string> names)
    {
        lock (participants) foreach (var name in names) startupActors.Add(name);
    }
    /// <summary>Allows only named preparation commands on mixed actors while
    /// trading remains blocked. Configuration is frozen before startup activation.</summary>
    public void ConfigurePreparationCommands(IReadOnlyDictionary<string, IReadOnlyCollection<string>> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        if (commands.Count > 16 || commands.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null
            || pair.Value.Count is < 1 or > 16 || pair.Value.Any(string.IsNullOrWhiteSpace)))
            throw new ArgumentException("Bounded actor names and explicit preparation verbs are required.", nameof(commands));
        var copied = commands.ToDictionary(pair => pair.Key, pair => pair.Value.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        lock (participants)
        {
            if (startupActive || active) throw new InvalidOperationException("Preparation commands must be configured before activation.");
            foreach (var (actor, verbs) in copied)
            { preparationCommands[actor] = verbs; startupActors.Add(actor); }
        }
    }
    public void DemandPreparationCommand(string actorName, string verb)
    {
        if (!enabled || BusinessIsActive) return;
        lock (participants)
        {
            if (preparationCommands.TryGetValue(actorName, out var verbs)
                && (!IsComplete || !startup.Task.IsCompletedSuccessfully || !verbs.Contains(verb)))
                throw new InvalidOperationException("BOOTSTRAP.PREPARATION_COMMAND_ONLY: " + actorName + "/" + verb);
        }
    }
    bool IsStartupActor(string? name) => name is not null && startupActors.Contains(name);

    public static ActorSystemBootstrap For(IActorSupervisor supervisor) => Instances.GetValue(supervisor, _ => new());
    public void RequireCoordinatedStartup() => enabled = true;
    public async ValueTask InitializeAsync(Func<ValueTask> initialize)
    {
        var previous = Initialization.Value;
        Initialization.Value = this;
        try { await initialize().ConfigureAwait(false); }
        finally { Initialization.Value = previous; }
    }
    public bool IsComplete => !enabled || ready.Task.IsCompletedSuccessfully;
    public void Complete() => ready.TrySetResult();
    public void Fail(Exception error) { ready.TrySetException(error); business.TrySetException(error); startup.TrySetException(error); }
    public Task WaitAsync(CancellationToken token) => enabled ? ready.Task.WaitAsync(token) : Task.CompletedTask;
    public async Task WaitForProcessingAsync(ActorThreadId thread, CancellationToken token)
    {
        if (!enabled) return;
        await ready.Task.WaitAsync(token).ConfigureAwait(false);
        if (thread.Name is not ("ApplicationCommand" or "ApplicationEvent"))
        {
            await Task.WhenAny(startup.Task, business.Task).WaitAsync(token).ConfigureAwait(false);
            await (IsStartupActor(thread.Name) ? startup.Task : business.Task).WaitAsync(token).ConfigureAwait(false);
            Task? initialized;
            lock (participants)
            {
                if (stoppedBeforeActivation.Contains(thread.MailboxId))
                    throw new InvalidOperationException("Actor was stopped before application activation.");
                initialized = actorActivation.GetValueOrDefault(thread.MailboxId)?.Task;
            }
            if (initialized is not null) await initialized.WaitAsync(token).ConfigureAwait(false);
        }
    }
    public Task WaitForBusinessAsync(string actorName, CancellationToken token)
        => !enabled ? Task.CompletedTask : actorName == "ApplicationCommand" ? ready.Task.WaitAsync(token)
            : (IsStartupActor(actorName) ? startup.Task : business.Task).WaitAsync(token);
    public void BeginBusinessStartup()
    {
        if (!IsComplete) throw new InvalidOperationException("Business processing requires completed system bootstrap.");
        business.TrySetResult();
    }

    /// <summary>Infrastructure startup registers work without executing it. Restarts activate immediately only after Application activation.</summary>
    public ValueTask RegisterAsync(object owner, int order, Func<CancellationToken, ValueTask> start, CancellationToken token, string? actorName = null)
    {
        lock (participants)
        {
            if (enabled && !active && !(startupActive && IsStartupActor(actorName)))
            {
                participants[owner] = (order, start, actorName);
                return ValueTask.CompletedTask;
            }
        }
        return start(token);
    }

    public ValueTask RegisterActorAsync(object owner, ActorMailboxId mailbox, int order, Func<CancellationToken, ValueTask> start, CancellationToken token)
    {
        var initialized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (participants)
        {
            stoppedBeforeActivation.Remove(mailbox);
            actorActivation[mailbox] = initialized;
        }
        return RegisterAsync(owner, order, async ct =>
        {
            try { await start(ct).ConfigureAwait(false); initialized.TrySetResult(); }
            catch (Exception error) { initialized.TrySetException(error); throw; }
        }, token, mailbox.Name);
    }

    /// <summary>
    /// Rejects unstarted work on shutdown without releasing the business barrier. The activation
    /// gate excludes a concurrent StartApplication; delivery ownership must be returned to the
    /// transport by the supplied callback, never acknowledged as successful business processing.
    /// </summary>
    public async ValueTask<bool> StopBeforeActivationAsync(ActorMailboxId mailbox, Func<ValueTask> rejectPending, CancellationToken token)
    {
        if (!enabled || mailbox.Name is "ApplicationCommand" or "ApplicationEvent") return false;
        await activation.WaitAsync(token).ConfigureAwait(false);
        try
        {
            lock (participants)
            {
                var released = IsStartupActor(mailbox.Name) ? startup.Task : business.Task;
                if (released.IsCompletedSuccessfully) return false;
                stoppedBeforeActivation.Add(mailbox);
                foreach (var owner in participants.Where(item => item.Value.Actor == mailbox.Name).Select(item => item.Key).ToArray())
                    participants.Remove(owner);
                if (actorActivation.Remove(mailbox, out var pending))
                    pending.TrySetCanceled();
            }
            await rejectPending().ConfigureAwait(false);
            return true;
        }
        finally { activation.Release(); }
    }

    public async Task ActivateAsync(CancellationToken token)
    {
        if (!IsComplete) throw new InvalidOperationException("Business activation requires completed system bootstrap.");
        await activation.WaitAsync(token).ConfigureAwait(false);
        try
        {
            while (true)
            {
                KeyValuePair<object, (int Order, Func<CancellationToken, ValueTask> Start, string? Actor)>[] pending;
                lock (participants)
                {
                    pending = participants.OrderBy(value => value.Value.Order).ToArray();
                    if (pending.Length == 0) { active = true; break; }
                }
                foreach (var item in pending)
                {
                    token.ThrowIfCancellationRequested();
                    if (item.Value.Order > 0) BeginBusinessStartup();
                    await item.Value.Start(token).ConfigureAwait(false);
                    lock (participants) participants.Remove(item.Key);
                }
            }
            BeginBusinessStartup();
        }
        finally { activation.Release(); }
    }

    public async Task ActivateControlPlaneAsync(CancellationToken token)
    {
        if (!IsComplete) throw new InvalidOperationException("Control-plane activation requires completed bootstrap.");
        KeyValuePair<object, (int Order, Func<CancellationToken, ValueTask> Start, string? Actor)>[] pending;
        lock (participants) pending = participants.Where(value => value.Value.Order < 0).ToArray();
        foreach (var item in pending)
        {
            await item.Value.Start(token).ConfigureAwait(false);
            lock (participants) participants.Remove(item.Key);
        }
    }

    /// <summary>Only reference/configuration, feed and seed actors run during operational initialization.</summary>
    public async Task ActivateStartupAsync(CancellationToken token)
    {
        if (!IsComplete) throw new InvalidOperationException("Startup initialization requires completed bootstrap.");
        await activation.WaitAsync(token).ConfigureAwait(false);
        try
        {
            startup.TrySetResult();
            while (true)
            {
                KeyValuePair<object, (int Order, Func<CancellationToken, ValueTask> Start, string? Actor)>[] pending;
                lock (participants)
                {
                    pending = participants.Where(item => IsStartupActor(item.Value.Actor)).OrderBy(item => item.Value.Order).ToArray();
                    if (pending.Length == 0) { startupActive = true; break; }
                }
                foreach (var item in pending)
                {
                    await item.Value.Start(token).ConfigureAwait(false);
                    lock (participants) participants.Remove(item.Key);
                }
            }
        }
        finally { activation.Release(); }
    }
}
