namespace TomasAI.IFM.Shared.EventModelActor.Contracts;

/// <summary>Exact business clock owner for optional replay infrastructure.
/// Equal timestamps/generation values do not establish shared object ownership.</summary>
public interface IReplayClockBinding
{
    TimeProvider BusinessClock { get; }
}
