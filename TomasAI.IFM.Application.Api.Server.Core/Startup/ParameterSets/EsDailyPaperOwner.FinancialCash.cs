using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Broker cash under the actual session fence. Material updates follow normal accounting;
/// startup also requires the consumer's independent financial readback. This is neither spending
/// authority nor a crash-recovery receipt.</summary>
public sealed record EsDailyReconciledBrokerCash(Guid GrantId, Guid OwnerGeneration, long OwnerEpoch,
    string AccountAlias, string Currency, long BrokerGeneration, long CommitRevision,
    DateTime ObservedAtUtc, decimal GrossCash, bool Complete);

public sealed partial class EsDailyPaperOwner
{

    // Existing normal ownership/coverage validation remains authoritative. Only the
    // asynchronous financial owner publishes this record, after actual fill accounting.
    void PublishReconciledBrokerCash(Active active, BrokerSubmissionRecovery coverage)
    {
        _ = EsDailyBrokerRecoveryNormalizer.CurrentExposure(active.Grant, coverage, active.Session.OwnerEpoch);
        Volatile.Write(ref reconciledBrokerCash, new(active.Grant.GrantId, active.Grant.OwnerGeneration,
            active.Session.OwnerEpoch, coverage.AccountAlias, coverage.Account.Currency,
            coverage.BrokerGeneration, coverage.CommitRevision, coverage.Account.AsOfUtc,
            coverage.Account.CashBalance, coverage.Account.Complete));
    }

    /// <summary>Off-path financial-cache preparation reads the already reconciled broker cut.
    /// No broker or database operation is performed by this accessor.</summary>
    internal EsDailyReconciledBrokerCash? ReadReconciledBrokerCash()
    {
        var active = running;
        var cut = Volatile.Read(ref reconciledBrokerCash);
        return active is not null && ReferenceEquals(active,running) && cut is not null && cut.GrantId == active.Grant.GrantId &&
            cut.OwnerGeneration == active.Grant.OwnerGeneration && cut.OwnerEpoch == active.Session.OwnerEpoch
            ? cut : null;
    }
}
