using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;

/// <summary>Shared structural fields; dispatch still uses exact concrete command types.</summary>
public interface IBacktestingRunCommand : ICommand<BacktestingRunId>
{
    long ExpectedRevision { get; }
    long Generation { get; }
    string EvidenceSha256 { get; }
    string Detail { get; }
    DateTimeOffset RequestedAtUtc { get; }
}
