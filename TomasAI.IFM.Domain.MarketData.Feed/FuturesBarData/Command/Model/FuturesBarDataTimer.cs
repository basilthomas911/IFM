using System.Collections.Concurrent;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;

namespace TomasAI.IFM.Domain.MarketData.Feed.FuturesBarData.Command.Model;

/// <summary>
/// Owns one non-overlapping asynchronous bar callback per streaming entity.
/// </summary>
public sealed class FuturesBarDataTimer : IFuturesBarDataTimer, IReplayClockBinding
{
    public static readonly TimeSpan DefaultPeriod = TimeSpan.FromSeconds(15);
    readonly ConcurrentDictionary<FuturesBarDataStreamingId, Registration> _registrations = new();
    readonly TimeSpan _period;
    readonly TimeProvider _clock;
    readonly IReplayBusinessScheduler? _scheduler;
    public TimeProvider BusinessClock => _clock;

    public bool IsRunning(FuturesBarDataStreamingId entityId)
        => _registrations.TryGetValue(entityId, out var registration) && registration.IsRunning;

    public FuturesBarDataTimer() : this(DefaultPeriod)
    {
    }

    public FuturesBarDataTimer(TimeSpan period, TimeProvider? timeProvider = null, IReplayBusinessScheduler? replayScheduler = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(period, TimeSpan.Zero);
        _period = period;
        _clock = timeProvider ?? TimeProvider.System;
        _scheduler = replayScheduler;
        if (_scheduler is not null && !ReferenceEquals(_scheduler.BusinessClock, _clock))
            throw new ArgumentException("Futures bar timer and replay scheduler must share the business clock.", nameof(replayScheduler));
    }

    public bool Start(FuturesBarDataStreamingId entityId, Func<ValueTask> timerAction)
    {
        ArgumentNullException.ThrowIfNull(entityId);
        ArgumentNullException.ThrowIfNull(timerAction);

        if (_registrations.TryGetValue(entityId, out var previous) && previous.IsTerminal)
            _registrations.TryRemove(new KeyValuePair<FuturesBarDataStreamingId, Registration>(entityId, previous));
        var registration = new Registration(timerAction, _period, _clock, _scheduler, "FuturesBarData/" + entityId.Format());
        if (!_registrations.TryAdd(entityId, registration))
        {
            registration.DisposeUnstarted();
            return false;
        }

        try { registration.Start(); }
        catch
        {
            _registrations.TryRemove(new KeyValuePair<FuturesBarDataStreamingId, Registration>(entityId, registration));
            registration.DisposeUnstarted();
            throw;
        }
        return true;
    }

    public async ValueTask<bool> StopAsync(FuturesBarDataStreamingId entityId)
    {
        ArgumentNullException.ThrowIfNull(entityId);
        if (!_registrations.TryGetValue(entityId, out var registration))
            return false;

        try
        {
            await registration.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            _registrations.TryRemove(
                new KeyValuePair<FuturesBarDataStreamingId, Registration>(entityId, registration));
        }

        return true;
    }

    public async ValueTask StopAllAsync()
    {
        var registrations = _registrations.ToArray();
        try
        {
            await Task.WhenAll(
                registrations.Select(static item => item.Value.StopAsync().AsTask())).ConfigureAwait(false);
        }
        finally
        {
            foreach (var registration in registrations)
                _registrations.TryRemove(registration);
        }
    }

    sealed class Registration(Func<ValueTask> callback, TimeSpan period, TimeProvider clock, IReplayBusinessScheduler? scheduler, string owner) : IAsyncDisposable
    {
        readonly CancellationTokenSource _stopping = new();
        readonly System.Threading.Lock _lifecycleLock = new();
        Task _loopTask = Task.CompletedTask;
        Task? _stopTask;
        Task _cancellationTask = Task.CompletedTask;
        IDisposable? _logicalRegistration;
        bool _started;
        bool _stopped;
        internal bool IsTerminal { get { lock (_lifecycleLock) return _started && (scheduler is null ? _loopTask.IsCompleted : _stopped || _loopTask.IsFaulted); } }
        internal bool IsRunning { get { lock (_lifecycleLock) return _started && !_stopped && (scheduler is null ? !_loopTask.IsCompleted : !_loopTask.IsFaulted); } }

        public void Start()
        {
            lock (_lifecycleLock)
            {
                if (_started || _stopped)
                    return;

                if (scheduler is null) _loopTask = RunAsync();
                else _logicalRegistration = scheduler.Schedule(owner, period, period, ExecuteLogicalAsync);
                _started = true;
            }
        }

        /// <summary>Releases a rejected registration before it owns a callback loop.</summary>
        public void DisposeUnstarted()
        {
            lock (_lifecycleLock)
            {
                if (_started || _stopped) return;
                _stopped = true;
                _stopTask = Task.CompletedTask;
                _stopping.Dispose();
            }
        }

        public ValueTask DisposeAsync() => StopAsync();

        public ValueTask StopAsync()
        {
            lock (_lifecycleLock)
            {
                if (!_stopped)
                {
                    _stopped = true;
                    _logicalRegistration?.Dispose();
                    _cancellationTask = _stopping.CancelAsync();
                }
                return new ValueTask(_stopTask ??= CompleteStopAsync());
            }
        }

        async Task CompleteStopAsync()
        {
            try
            {
                await Task.WhenAll(_cancellationTask, _loopTask).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                // Expected completion after the registration is stopped.
            }
            finally
            {
                _stopping.Dispose();
            }
        }

        async ValueTask ExecuteLogicalAsync(CancellationToken token)
        {
            Task pending;
            lock (_lifecycleLock)
            {
                if (_stopped) return;
                token.ThrowIfCancellationRequested();
                if (!_loopTask.IsCompleted) throw new InvalidOperationException("FUTURES_BAR.LOGICAL_CALLBACK_OVERLAP");
                try { pending = _loopTask = callback().AsTask(); }
                catch (Exception error) { pending = _loopTask = Task.FromException(error); }
            }
            await pending.ConfigureAwait(false);
        }

        async Task RunAsync()
        {
            using var timer = new PeriodicTimer(period, clock);
            while (await timer.WaitForNextTickAsync(_stopping.Token).ConfigureAwait(false))
                await callback().ConfigureAwait(false);
        }
    }
}
