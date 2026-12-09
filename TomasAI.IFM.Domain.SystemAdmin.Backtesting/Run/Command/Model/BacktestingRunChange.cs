using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Model;

public sealed record BacktestingRunChange(BacktestingRun? Run, string? Rejection = null, bool AlreadyApplied = false)
{
    public bool Accepted => Rejection is null && Run is not null;
}
