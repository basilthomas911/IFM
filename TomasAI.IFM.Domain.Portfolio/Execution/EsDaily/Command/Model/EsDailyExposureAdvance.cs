using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;

/// <summary>A fresh off-path account read can refresh an unchanged committed cut; it cannot invent financial changes.</summary>
public static class EsDailyExposureAdvance
{
    public static bool IsValid(EsDailyExposureEvidence? previous, EsDailyExposureEvidence next)
    {
        if (next.SnapshotRevision <= 0) return false;
        if (previous is null || next.SnapshotRevision > previous.SnapshotRevision) return true;
        return next.SnapshotRevision == previous.SnapshotRevision && next.ObservedAtUtc > previous.ObservedAtUtc &&
            next.BrokerOwnerEpoch == previous.BrokerOwnerEpoch && next.SignedPosition == previous.SignedPosition &&
            next.TradeId == previous.TradeId && next.PositionGeneration == previous.PositionGeneration && next.Contract == previous.Contract &&
            next.ConfirmedCash == previous.ConfirmedCash && next.CoverageComplete == previous.CoverageComplete &&
            next.CoveredSubmissionIds.AsSpan().SequenceEqual(previous.CoveredSubmissionIds);
    }
}
