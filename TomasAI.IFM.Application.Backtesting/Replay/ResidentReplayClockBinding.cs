using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Application-facing identity; concrete Run work registries retain their exact clock binding.</summary>
public sealed class ResidentReplayClockBinding(ResidentReplayTimeProvider clock) : IReplayClockBinding
{
    public TimeProvider BusinessClock { get; } = clock ?? throw new ArgumentNullException(nameof(clock));
}
