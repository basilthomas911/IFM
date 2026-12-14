using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant;

/// <summary>Host-prepared published-policy facts. Strategy messages cannot populate this authority cache.</summary>
public sealed record EsDailyPreparedGrantEnvelope(int PortfolioId, int FundId, string AccountAlias,
    string Contract, string PolicyHash, Guid OwnerGeneration, FinancialAuthorityReference Authority,
    CapacityRequirements Envelope, long PublishedSourceEventId, DateTime ValidUntilUtc,
    decimal InitialAccountCash, DateTime AccountObservedAtUtc, FinancialAuthorityReference[]? DeploymentAuthorities = null);

public sealed class EsDailyStandingGrantPreparation(EsDailyExecutionHostPermit permit, TimeProvider? timeProvider = null)
{
    readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    EsDailyPreparedGrantEnvelope? prepared;

    public void Publish(EsDailyPreparedGrantEnvelope value, EsDailyExecutionHostPermit capability)
    {
        if (!ReferenceEquals(permit, capability) || value.PublishedSourceEventId <= 0 || value.PolicyHash.Length != 64 ||
            value.PortfolioId <= 0 || value.FundId <= 0 || value.OwnerGeneration == Guid.Empty ||
            value.ValidUntilUtc.Kind != DateTimeKind.Utc || value.ValidUntilUtc <= clock.GetUtcNow().UtcDateTime ||
            value.InitialAccountCash <= 0 || value.AccountObservedAtUtc.Kind != DateTimeKind.Utc ||
            value.AccountObservedAtUtc > clock.GetUtcNow().UtcDateTime ||
            clock.GetUtcNow().UtcDateTime - value.AccountObservedAtUtc > TimeSpan.FromSeconds(2) ||
            value.Envelope.ContentHash != CapacityAdmissionModel.Hash(value.Envelope))
            throw new InvalidOperationException("Published Portfolio policy preparation is missing or invalid.");
        // Detach arrays from the preparation caller. Grant issuance may run concurrently with the next preparation.
        var envelope = value.Envelope with { Exposures = value.Envelope.Exposures.ToArray() };
        Volatile.Write(ref prepared, value with { Envelope = envelope, DeploymentAuthorities = value.DeploymentAuthorities?.ToArray() });
    }

    public CapacityRequirements Require(IssueEsDailyStandingGrantCommand command)
    {
        var value = Volatile.Read(ref prepared);
        var body = command.Body;
        if (value is null || value.PortfolioId != command.PortfolioId || value.FundId != body.FundId ||
            value.AccountAlias != body.AccountAlias || value.Contract != body.ExactContract || value.PolicyHash != body.PolicyHash ||
            value.OwnerGeneration != body.OwnerGeneration || value.Authority != body.Authority ||
            !(value.DeploymentAuthorities ?? []).SequenceEqual(body.DeploymentAuthorities ?? []) ||
            value.InitialAccountCash != body.InitialAccountCash ||
            clock.GetUtcNow().UtcDateTime - value.AccountObservedAtUtc > TimeSpan.FromSeconds(2) ||
            value.ValidUntilUtc <= clock.GetUtcNow().UtcDateTime || value.ValidUntilUtc < body.ValidUntilUtc)
            throw new FinancialOperationException(FinancialReasons.AuthorityDenied, "Current independently published grant preparation is unavailable.");
        return value.Envelope with { Exposures = value.Envelope.Exposures.ToArray() };
    }
}
