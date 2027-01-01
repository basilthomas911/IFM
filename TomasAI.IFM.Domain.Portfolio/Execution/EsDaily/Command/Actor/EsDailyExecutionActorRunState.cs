using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Framework.SequenceId;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;

/// <summary>Explicit state selection for a resident physical submission actor.</summary>
public interface IEsDailyExecutionActorRunAccessor
{
    EsDailyExecutionActorRunState RequireCurrent();
    IEsDailyExecutionActorRunLease CaptureCurrent();
}

public interface IEsDailyExecutionActorRunBinding : IEsDailyExecutionActorRunAccessor
{
    void BindCurrent(EsDailyExecutionActorRunState state);
    void ReleaseCurrent(EsDailyExecutionActorRunState state);
}

public interface IEsDailyExecutionActorRunLease : IDisposable
{
    IDisposable Enter();
}

/// <summary>Run-owned execution data; constructing it starts no actor or thread.
/// All submission and protection algorithms remain in the normal execution actor.</summary>
public sealed class EsDailyExecutionActorRunState
{
    internal readonly EsDailyTradeExecutionCommandState State = new();
    internal readonly ITradeBroker Broker;
    internal readonly IEsDailyPortfolioRiskEvaluator RiskEvaluator;
    internal readonly ICachedSequenceIdPool OpeningIds, ClosingIds, TradeIds;
    internal readonly EsDailyExecutionSourceBuffer Sources;
    internal readonly EsDailyExecutionRuntimeOptions Options;
    internal readonly EsDailyExecutionHostPermit Permit;
    internal readonly TimeProvider Clock;
    internal EsDailyExecutionSourceBuffer.Reservation? ClosingOutput, ExposureOutput;
    internal int Prepared, FreshRecovery, Stalled;
    internal bool Retired;
    public TimeProvider BusinessClock => Clock;
    public string AccountAlias => Broker.AccountAlias;
    public string Lane => Options.Lane;
    public bool IsRetired => Retired;

    public EsDailyExecutionActorRunState(ITradeBroker broker, ICachedSequenceIdPool openingIds,
        ICachedSequenceIdPool closingIds, ICachedSequenceIdPool tradeIds, EsDailyExecutionSourceBuffer sources,
        EsDailyExecutionRuntimeOptions options, EsDailyExecutionHostPermit permit,
        IEsDailyPortfolioRiskEvaluator riskEvaluator, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(broker); ArgumentNullException.ThrowIfNull(openingIds);
        ArgumentNullException.ThrowIfNull(closingIds); ArgumentNullException.ThrowIfNull(tradeIds);
        ArgumentNullException.ThrowIfNull(sources); ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(permit); ArgumentNullException.ThrowIfNull(riskEvaluator);
        ArgumentNullException.ThrowIfNull(clock);
        if (options.MaximumEvidenceAge <= TimeSpan.Zero || options.ShutdownDeadline <= TimeSpan.Zero ||
            options.DispatchSoftDeadline <= TimeSpan.Zero || options.OwnerStallDeadline <= options.DispatchSoftDeadline ||
            !options.Lane.StartsWith("Emulator/", StringComparison.Ordinal) || !options.Lane.EndsWith("/ES/Daily", StringComparison.Ordinal) ||
            options.Lane != $"Emulator/{Uri.EscapeDataString(broker.AccountAlias)}/ES/Daily" ||
            broker.Environment != BrokerEnvironment.Emulator || ReferenceEquals(openingIds, closingIds))
            throw new ArgumentException("An isolated ES/Daily emulator profile and distinct prepared pools are required.");
        Broker = broker; OpeningIds = openingIds; ClosingIds = closingIds; TradeIds = tradeIds;
        Sources = sources; Options = options; Permit = permit; RiskEvaluator = riskEvaluator; Clock = clock;
        State.BindClock(clock);
    }
}
