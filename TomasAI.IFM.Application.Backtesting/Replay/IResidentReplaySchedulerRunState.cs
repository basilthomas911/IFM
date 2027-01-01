namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Run-owned scheduler exposed through the selected composite financial state.</summary>
public interface IResidentReplaySchedulerRunState
{
    ReplayBusinessScheduler Scheduler { get; }
}
