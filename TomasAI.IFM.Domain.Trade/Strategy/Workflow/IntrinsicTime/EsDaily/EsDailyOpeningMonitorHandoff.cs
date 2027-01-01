using MessagePack;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Resolves actual accepted fills and catches up ordered source events before the first position publication.</summary>
public sealed class EsDailyOpeningMonitorHandoff(IDbContextFactory databases, EsDailySourceReadStore source,
    EsDailyDecisionSourceVerifier verifier)
{
    public async Task<EsDailyPositionMonitoring> PrepareAsync(EstablishedTradeDefinition offered, CancellationToken token)
    {
        var actual = await databases.TradeDb.GetEstablishedTradeAsync(offered.Id, token).ConfigureAwait(false);
        if (actual?.DailyFuturesEntry?.EsDaily is not { } evidence || actual.Legs.Length != 1 || actual.OriginalFills.Length != 1
            || !MessagePackSerializer.Serialize(actual with { OpeningPositionSnapshot = null, OpeningHistoryValuation = null })
                .SequenceEqual(MessagePackSerializer.Serialize(offered with { OpeningPositionSnapshot = null, OpeningHistoryValuation = null }))
            || !await verifier.VerifyAsync(evidence, token).ConfigureAwait(false))
            throw new InvalidOperationException("ES_DAILY.ACTUAL_OPENING_TRADE_REQUIRED");
        var fill = actual.OriginalFills[0];
        var leg = actual.Legs[0];
        var execution = await databases.TradeDb.GetOrderExecutionAsync(new(actual.Id.PortfolioId, actual.Id.FundId, actual.Id.OrderId), actual.ExecutionAttemptId, token).ConfigureAwait(false);
        if (execution is null || execution.Order.PositionType != TradeOrderPositionType.Opening
            || execution.Order.PortfolioApprovalId == Guid.Empty || execution.Order.RequiredCapital <= 0
            || execution.Order.Components.Length != 1 || leg.CashMultiplier != 50 || Math.Abs(fill.SignedQuantity) != 1
            || fill.SignedQuantity != evidence.Decision.TradeDirection || fill.ContractId != evidence.SessionId.Contract
            || !execution.Fills.Contains(fill) || fill.FilledAtUtc.Kind != DateTimeKind.Utc)
            throw new InvalidOperationException("ES_DAILY.ACTUAL_FILL_AUTHORIZATION_REQUIRED");
        var journal = await source.ExitFramesAsync(evidence.SessionId, evidence.SourceEpoch, token).ConfigureAwait(false);
        var fillNs = (fill.FilledAtUtc.Ticks - DateTime.UnixEpoch.Ticks) * 100;
        if (journal.Length == 0 || !journal.Any(value => value.Ordinal == evidence.Decision.SignalOrdinal && value.EventNs == evidence.Decision.SignalNs))
            throw new InvalidOperationException("ES_DAILY.OPENING_SOURCE_ANCHOR_MISSING");
        var eligible = journal.Where(value => value.Ordinal > evidence.Decision.SignalOrdinal && value.EventNs >= fillNs).ToArray();
        var first = eligible.FirstOrDefault()?.Ordinal ?? journal[^1].Ordinal + 1;
        var monitor = EsDailyMonitoring.Start(evidence, fill.ExecutionFillId, fill.Price, fillNs, first,
            execution.Order.RequiredCapital / 50, true, execution.Order.ValidUntilUtc, fill.Commission+fill.ModeledExecutionCostUsd);
        if ((await source.SessionAsync(evidence.SessionId, token).ConfigureAwait(false))?.SourceInputsIncomplete == true)
            monitor = monitor with { ExitReason = "ENTRY.PROTECTION.SOURCE_INPUTS_UNAVAILABLE", ExitNs = fillNs };
        foreach (var frame in eligible)
            monitor = EsDailyMonitoring.Observe(monitor, Frame(evidence, frame));
        return monitor;
    }
    public static EsDailyMonitoringFrame Frame(EsDailyEntryEvidence evidence, EsDailyExitSourceFrame frame) => new(
        evidence.SourceEpoch, evidence.SessionId.Contract, evidence.SessionId.Date, frame.Ordinal, frame.EventNs, frame.Price, frame.Size,
        frame.BullExtension, frame.BullDirection, frame.BearExtension, frame.BearDirection, frame.SourceUnqualified){TrendExtremeField=frame.TrendExtremeField,ObservationAvailableNs=frame.ObservationAvailableNs,TrendExtremeCoverage=frame.TrendExtremeCoverage};
}
