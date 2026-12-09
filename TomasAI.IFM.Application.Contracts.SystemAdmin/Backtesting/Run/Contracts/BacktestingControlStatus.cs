using MessagePack;

namespace TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

/// <summary>Idle control host is valid; active receipt is independent of a run worker's availability.</summary>
[MessagePackObject]
public sealed record BacktestingControlStatus([property: Key(0)] BacktestingRun? ActiveRun,
    [property: Key(1)] BacktestingRun? CurrentRun = null);
