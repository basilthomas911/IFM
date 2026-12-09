namespace TomasAI.IFM.Shared.EventModelActor.Contracts;

/// <summary>Future business work runs only when an admitted logical timer frame
/// owns it. Registration captures no current frame and is not pending work in
/// its registration frame. Physical supervision/lifetime waits stay separate.</summary>
public interface IReplayBusinessScheduler : IReplayClockBinding
{
    IDisposable Schedule(string owner, TimeSpan dueTime, TimeSpan period, Func<CancellationToken, ValueTask> execute);
}
