using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Owner-local acknowledgement of successfully reconciled retained facts, never a durable recovery substitute.</summary>
public sealed class EsDailyAccountingCheckpoint
{
    string? completed;
    public long CompletedCuts { get; private set; }
    public long UnchangedChecks { get; private set; }

    public static string Cut(Guid grant, Guid ownerGeneration, BrokerSubmissionRecovery coverage)
        => FinancialCanonicalHash.Compute(new
        {
            grant, ownerGeneration, coverage.AccountAlias, coverage.OwnerEpoch, coverage.BrokerGeneration,
            Account = new { coverage.Account.AccountAlias, coverage.Account.Currency, coverage.Account.Generation,
                coverage.Account.CashBalance, coverage.Account.Complete, coverage.Account.Positions },
            coverage.Orders, coverage.Observations, coverage.Identities, coverage.Receipts
        });

    public async Task<bool> ReconcileAsync(Guid grant, Guid ownerGeneration, BrokerSubmissionRecovery coverage,
        Func<Task> reconcile)
    {
        // Commit revision, observation time, quote marks and available margin can
        // advance without a new order/fill. Retained facts and cash remain checked.
        var cut = Cut(grant, ownerGeneration, coverage);
        if (cut == completed) { UnchangedChecks++; return false; }
        await reconcile().ConfigureAwait(false);
        completed = cut; // A failed posting/evidence read must be retried.
        CompletedCuts++;
        return true;
    }
}
