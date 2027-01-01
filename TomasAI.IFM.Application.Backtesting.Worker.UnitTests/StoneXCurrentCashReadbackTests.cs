using System.Globalization;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

/// <summary>Independent broker-cash versus financial-readback coherence at the off-path cache boundary.</summary>
public sealed class StoneXCurrentCashReadbackTests
{
    static readonly DateTime At = new(2026, 11, 4, 14, 30, 10, DateTimeKind.Utc);
    static EsDailyExecutionGrant Grant() => new()
    {
        GrantId = Guid.NewGuid(), OwnerGeneration = Guid.NewGuid(), PortfolioId = 101, BookId = 201, FundId = 701,
        AccountAlias = "Owned.StoneX.Account", GrantRevision = 7, AuthorityEpoch = 3, CommittedEventId = 10,
        AvailableCash = 250000m, InitialAccountCash = 250000m, CapitalPolicy = new(),
        Envelope = new() { MarginFunding = 21750m, FeeReserve = 65.70m, VariationReserve = 226125m,
            GrossContracts = 15, PositionSlots = 1, LossCharge = 100000m }
    };
    static EsDailyStandingGrantReadback Ledger(EsDailyExecutionGrant grant, decimal cash) => new(12, cash, 0,
        [new(grant.GrantId, grant.BookId, grant.FundId, "EsDailyStandingGrant", "USD",
            EsDailyStandingGrantReadbackRules.OwnFunding(grant), grant.GrantRevision,
            $"Command.EsDailyStandingGrantCommand.{grant.PortfolioId}.{grant.GrantId:N}", grant)]);
    static EsDailyReconciledBrokerCash Broker(EsDailyExecutionGrant grant, decimal cash) => new(grant.GrantId,
        grant.OwnerGeneration, 2, grant.AccountAlias, "USD", 1, 22, At, cash, true);

    [Theory]
    [InlineData("249967.15")]
    [InlineData("257421.80")]
    [InlineData("234671.80")]
    [InlineData("223821.80")]
    [InlineData("233677.36")]
    public void Current_reconciled_cash_after_fees_profit_or_loss_matches_without_rewriting_initial_grant(string text)
    {
        var cash = decimal.Parse(text, CultureInfo.InvariantCulture); var grant = Grant();
        var ledger = Ledger(grant, cash); var broker = Broker(grant, cash);
        Assert.False(EsDailyStandingGrantReadbackRules.Matches(grant, ledger, 12, grant.AvailableCash, false));
        Assert.True(EsDailyStandingGrantReadbackRules.MatchesCurrentBrokerCash(grant, ledger, 12, broker, At));
        Assert.Equal(250000m, grant.AvailableCash);
        Assert.Equal(247940.70m, EsDailyStandingGrantReadbackRules.OwnFunding(grant));
    }

    [Theory]
    [InlineData("cash")]
    [InlineData("grant")]
    [InlineData("owner")]
    [InlineData("epoch")]
    [InlineData("account")]
    [InlineData("currency")]
    [InlineData("incomplete")]
    [InlineData("generation")]
    [InlineData("commit")]
    [InlineData("future")]
    public void Foreign_incomplete_or_different_current_broker_cash_cannot_restore_owned_funding(string fault)
    {
        var grant = Grant(); var ledger = Ledger(grant, 257421.80m); var broker = Broker(grant, 257421.80m);
        broker = fault switch
        {
            "cash" => broker with { GrossCash = grant.AvailableCash },
            "grant" => broker with { GrantId = Guid.NewGuid() },
            "owner" => broker with { OwnerGeneration = Guid.NewGuid() },
            "epoch" => broker with { OwnerEpoch = 0 },
            "account" => broker with { AccountAlias = "Foreign" },
            "currency" => broker with { Currency = "CAD" },
            "incomplete" => broker with { Complete = false },
            "generation" => broker with { BrokerGeneration = 0 },
            "commit" => broker with { CommitRevision = 0 },
            _ => broker with { ObservedAtUtc = At.AddTicks(1) }
        };
        Assert.False(EsDailyStandingGrantReadbackRules.MatchesCurrentBrokerCash(grant, ledger, 12, broker, At));
    }

    [Theory]
    [InlineData("revision")]
    [InlineData("reservation")]
    [InlineData("missing-hold")]
    [InlineData("foreign-hold")]
    [InlineData("changed-envelope")]
    public void Current_cash_does_not_bypass_financial_revision_reservations_or_exact_hold_ownership(string fault)
    {
        var grant = Grant(); var ledger = Ledger(grant, 257421.80m); var broker = Broker(grant, 257421.80m);
        ledger = fault switch
        {
            "revision" => ledger with { Revision = 11 },
            "reservation" => ledger with { Reservations = 1 },
            "missing-hold" => ledger with { Pending = [] },
            "foreign-hold" => ledger with { Pending = [ledger.Pending[0] with { FundId = 702 }] },
            _ => ledger with { Pending = [ledger.Pending[0] with { Grant = grant with { AvailableCash = 300000m } }] }
        };
        Assert.False(EsDailyStandingGrantReadbackRules.MatchesCurrentBrokerCash(grant, ledger, 12, broker, At));
    }

    [Theory]
    [InlineData("257421.80", "250000", 15)]
    [InlineData("234671.80", "234671.80", 14)]
    [InlineData("223821.80", "223821.80", 13)]
    public void Restored_owned_funding_uses_current_cash_but_never_expands_the_original_grant(string cashText, string expectedText, int contracts)
    {
        var cash = decimal.Parse(cashText, CultureInfo.InvariantCulture); var grant = Grant();
        var financial = new FinancialAuthorityPreparationSnapshot(new() { PortfolioId = grant.PortfolioId,
            BookId = grant.BookId, AuthorityEpoch = grant.AuthorityEpoch }, 12, grant.AuthorityEpoch, "Active",
            new Dictionary<int, decimal> { [grant.FundId] = cash - EsDailyStandingGrantReadbackRules.OwnFunding(grant) });
        Assert.True(EsDailyStandingGrantReadbackRules.MatchesCurrentBrokerCash(grant, Ledger(grant, cash), 12, Broker(grant, cash), At));
        var within = EsDailyExecutionStage.WithinStandingGrant(financial, grant);
        Assert.Equal(decimal.Parse(expectedText, CultureInfo.InvariantCulture), within.AvailableCash[grant.FundId]);
        Assert.Equal(contracts, EsDailyQuantityModel.SizeWithinAuthority(grant, within.AvailableCash[grant.FundId],
            new() { GrossContracts = 1, LossCharge = 1750m }, 100000m));
        Assert.Equal(15, grant.Envelope.GrossContracts);
    }
}
