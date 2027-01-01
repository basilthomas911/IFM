using FluentAssertions;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Financial;

public sealed class BrokerExecutionAccountingModelTests
{
    [Theory]
    [InlineData(TradeOrderPositionType.Opening, 1, 100, 0)]
    [InlineData(TradeOrderPositionType.Closing, -1, 120, 1000)]
    public void Explicit_intraday_variation_policy_omits_principal_and_realizes_actual_close_basis_in_cash(
        TradeOrderPositionType type, int quantity, decimal price, decimal expectedRealized)
    {
        var fixture = Fixture(type, quantity, price, 2.5m);
        var component = fixture.Input.Order.Components[0];
        var input = fixture.Input with { IntradayFuturesVariationMargin = true,
            OpeningSignedSettlementByLeg = type == TradeOrderPositionType.Closing ? new Dictionary<Guid, decimal> { [fixture.LegId] = 5000 } : null,
            Order = fixture.Input.Order with { BrokerEnvironment = BrokerEnvironment.Emulator,
                Components = [component with { Legs = component.Legs.Select(leg => leg with { AssetFamily = TradeAssetFamily.Futures }).ToArray() }] },
            Configuration = fixture.Input.Configuration with { Rules = [.. fixture.Input.Configuration.Rules,
                Rule(LedgerTransactionKind.OpeningBalance, 2, 4, false)] } };
        var batch = BrokerExecutionAccountingModel.Create(input);
        batch.Items.Should().NotContain(item => item.TransactionKind == LedgerTransactionKind.TradeSettlement);
        batch.Items.Single(item => item.TransactionKind == LedgerTransactionKind.Commission).Amount.Should().Be(2.5m);
        if (type == TradeOrderPositionType.Closing)
            batch.Items.Single(item => item.TransactionKind == LedgerTransactionKind.RealizedPnl).Amount.Should().Be(expectedRealized);
        else batch.Items.Should().HaveCount(1);
        var legacy = BrokerExecutionAccountingModel.Create(input with { IntradayFuturesVariationMargin = false });
        legacy.Items.Should().Contain(item => item.TransactionKind == LedgerTransactionKind.TradeSettlement);
    }

    [Theory][InlineData(1)][InlineData(-1)]
    public void Fifteen_contract_variation_postings_match_reduction_and_final_close_cash(int direction)
    {
        var basis=new TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.EsDailyFillBasis();
        var entry=6000m+direction*.25m;basis.Open(4,15*direction,entry);
        LedgerPostingBatchRequest Batch(TradeOrderPositionType type,int q,decimal price,decimal commission,decimal? matched)
        {
            var f=Fixture(type,q,price,commission);var component=f.Input.Order.Components.Single();
            return BrokerExecutionAccountingModel.Create(f.Input with{IntradayFuturesVariationMargin=true,Configuration=f.Input.Configuration with{Rules=[..f.Input.Configuration.Rules,Rule(LedgerTransactionKind.OpeningBalance,2,4,false)]},
                OpeningSignedSettlementByLeg=matched is{} value?new Dictionary<Guid,decimal>{{f.LegId,value}}:null,
                Order=f.Input.Order with{BrokerEnvironment=BrokerEnvironment.Emulator,Components=[component with{Legs=component.Legs.Select(x=>x with{AssetFamily=TradeAssetFamily.Futures}).ToArray()}]}});
        }
        var open=Batch(TradeOrderPositionType.Opening,15*direction,entry,32.85m,null);
        var reduce=Batch(TradeOrderPositionType.Closing,-direction,6000m+direction*9.75m,2.19m,basis.Close(4,-direction));
        Assert.Equal(14*direction,basis.Remaining(4)!.Value.Quantity);
        var close=Batch(TradeOrderPositionType.Closing,-14*direction,6000m+direction*19.75m,30.66m,basis.Close(4,-14*direction));
        var all=open.Items.Concat(reduce.Items).Concat(close.Items).ToArray();
        Assert.DoesNotContain(all,x=>x.TransactionKind==LedgerTransactionKind.TradeSettlement);
        var pnl=all.Where(x=>x.TransactionKind==LedgerTransactionKind.RealizedPnl).Sum(x=>x.Amount);
        var fees=all.Where(x=>x.TransactionKind==LedgerTransactionKind.Commission).Sum(x=>x.Amount);
        Assert.Equal(14125m,pnl);Assert.Equal(65.70m,fees);Assert.Equal(264059.30m,250000m+pnl-fees);Assert.Null(basis.Remaining(4));
    }

    [Fact] public void Partial_realization_keeps_unclosed_MTM_and_original_valuation_identity()
    {
        var f=Fixture(TradeOrderPositionType.Closing,-1,110m,2.19m);
        var input=f.Input with{OpeningSignedSettlementByLeg=new Dictionary<Guid,decimal>{{f.LegId,5000m}},PositionRealization=new(7,15,1)};
        var request=BrokerExecutionAccountingModel.Create(input).Items.Single(x=>x.TransactionKind==LedgerTransactionKind.RealizedPnl);
        var rule=f.Input.Configuration.Rules.Single(x=>x.Kind==LedgerTransactionKind.RealizedPnl);
        Assert.Equal("7:4",LedgerPostingModel.PositionKey(request));
        Assert.Equal(1400m,LedgerPostingModel.RemainingUnrealized(request,1500m));
        var plan=LedgerPostingModel.Calculate(request,rule,1500m);
        Assert.Equal(100m,plan.Lines[0].Debit);
        var final=request with{PositionRealization=new(7,14,14)};
        Assert.Equal(0m,LedgerPostingModel.RemainingUnrealized(final,1400m));
        Assert.Equal(-93.33m,LedgerPostingModel.RemainingUnrealized(request,-100m));
        Assert.Throws<FinancialOperationException>(()=>LedgerPostingModel.Calculate(request with{PositionRealization=new(7,14,15)},rule,1500m));
        var fact=new AcceptedLedgerPosting{Request=request,RemainingUnrealized=1400m};
        var copy=MessagePack.MessagePackSerializer.Deserialize<AcceptedLedgerPosting>(MessagePack.MessagePackSerializer.Serialize(fact));
        Assert.Equal(1400m,copy.RemainingUnrealized);Assert.Equal(request.PositionRealization,copy.Request.PositionRealization);
    }

    [Fact]
    public void Later_commission_does_not_change_the_automatic_fill_settlement_identity()
    {
        var fixture = Fixture(TradeOrderPositionType.Opening, 1, 100m, 0m);
        var input = fixture.Input with { Order = fixture.Input.Order with { StrategyWorkflowId = Guid.NewGuid() } };
        var initial = BrokerExecutionAccountingModel.Create(input);
        var updated = BrokerExecutionAccountingModel.Create(input with { Fills = [input.Fills[0] with { Commission = 2.50m }] });
        var settlement = initial.Items.Single(item => item.TransactionKind == LedgerTransactionKind.TradeSettlement);
        var repeated = updated.Items.Single(item => item.TransactionKind == LedgerTransactionKind.TradeSettlement);
        repeated.Source.Should().Be(settlement.Source);
        updated.Items.Single(item => item.TransactionKind == LedgerTransactionKind.Commission).Source.SourceContentHash
            .Should().NotBe(settlement.Source.SourceContentHash);
    }

    [Fact]
    public void Automatic_futures_opening_retains_the_verified_manual_emulator_cash_economics()
    {
        var fixture = Fixture(TradeOrderPositionType.Opening, 1, 6000m, 2.50m);
        var component = fixture.Input.Order.Components.Single();
        var input = fixture.Input with { Order = fixture.Input.Order with
        {
            StrategyWorkflowId = Guid.NewGuid(), Components = [component with
            { Legs = component.Legs.Select(leg => leg with { AssetFamily = TradeAssetFamily.Futures }).ToArray() }]
        } };
        var batch = BrokerExecutionAccountingModel.Create(input);
        batch.Items.Should().HaveCount(2);
        batch.Items.Single(item => item.TransactionKind == LedgerTransactionKind.TradeSettlement).Amount.Should().Be(300000m);
        batch.Items.Single(item => item.TransactionKind == LedgerTransactionKind.Commission).Amount.Should().Be(2.50m);
    }

    public static TheoryData<bool, decimal> HistoricalMultiplierDeltas => new()
    { { false, -561.05m }, { true, -377.30m } };

    [Theory]
    [MemberData(nameof(HistoricalMultiplierDeltas))]
    public void Historical_multiplier_delta_links_original_journals_without_reposting_fills_or_commissions(bool trade1001, decimal expectedDelta)
    {
        var configuration = Fixture(TradeOrderPositionType.Opening, -1, 12.45m, .65m).Input.Configuration;
        var component = Guid.NewGuid(); var attempt = Guid.NewGuid(); var amendment = Guid.NewGuid();
        var at = new DateTime(2026, 11, 7, 15, 0, 0, DateTimeKind.Utc);
        var quantities = trade1001 ? new[] { 1, -1, -1, 1 } : new[] { -1, 1, -1, 1 };
        var prices = trade1001 ? new[] { 1m, 8.70m, 1m, 1m } : new[] { 12.45m, 1m, 1m, 1m };
        var legs = Enumerable.Range(0, 4).Select(index => new TradeLegDefinition {
            TradeLegId = Guid.NewGuid(), ContractId = $"ES-LEG-{index}", SignedQuantity = quantities[index], CashMultiplier = 1
        }).ToArray();
        var fills = legs.Select((leg, index) => new ExecutionFillEvidence {
            ExecutionFillId = Guid.NewGuid(), ExecutionAttemptId = attempt, ComponentId = component,
            TradeLegId = leg.TradeLegId, ContractId = leg.ContractId, SignedQuantity = leg.SignedQuantity,
            Price = prices[index], Commission = .65m, FilledAtUtc = at.AddDays(-20), ExternalExecutionId = $"original-{index}"
        }).ToArray();
        var original = new EstablishedTradeDefinition { Id = new(1,2,3,4), Legs = legs, OriginalFills = fills,
            SourceComponentId = component, ExecutionAttemptId = attempt, EvidenceRevision = 1 };
        var corrected = legs.Select(leg => leg with { CashMultiplier = 50 }).ToArray();
        var posted = fills.Select((fill, index) => new { fill.ExecutionFillId,
            Posting = new PostedOpeningSettlement(301 + index, fill.Price * fill.SignedQuantity) })
            .ToDictionary(item => item.ExecutionFillId, item => item.Posting);
        var batch = OpeningMultiplierReconciliation.Create(original, corrected, configuration, posted, amendment, at);
        batch.Items.Should().HaveCount(4);
        batch.Items.Sum(item => item.Amount).Should().Be(expectedDelta);
        batch.Items.Should().OnlyContain(item => item.TransactionKind == LedgerTransactionKind.TradeSettlement);
        batch.Items.Select(item => item.RelatedJournalId).Should().Equal(301L,302L,303L,304L);
        batch.Items.Select(item => item.Source.FillId).Should().OnlyHaveUniqueItems();
        batch.Items.Select(item => item.Source.SourceEventId).Should().OnlyHaveUniqueItems();
        OpeningMultiplierReconciliation.Create(original, corrected, configuration, posted, amendment, at).ManifestHash
            .Should().Be(batch.ManifestHash);
        original.Legs.Should().OnlyContain(leg => leg.CashMultiplier == 1);
        original.OriginalFills.Should().Equal(fills);
        var wrong = posted.ToDictionary(item => item.Key, item => item.Value);
        wrong[fills[0].ExecutionFillId] = new(301, -99);
        ((Action)(() => OpeningMultiplierReconciliation.Create(original, corrected, configuration, wrong, amendment, at)))
            .Should().Throw<ArgumentException>();
    }
    [Fact]
    public void Accepted_fill_hashes_are_independent_of_process_culture()
    {
        var fixture = Fixture(TradeOrderPositionType.Opening, 1, 100.25m, 2.50m);
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            var first = BrokerExecutionAccountingModel.Create(fixture.Input);
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
            var second = BrokerExecutionAccountingModel.Create(fixture.Input);
            second.ManifestHash.Should().Be(first.ManifestHash);
            second.Items.Select(x => x.Source.SourceContentHash)
                .Should().Equal(first.Items.Select(x => x.Source.SourceContentHash));
            second.Items.Select(x => x.MovementEvidence.ContentHash)
                .Should().Equal(first.Items.Select(x => x.MovementEvidence.ContentHash));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Opening_fill_creates_confirmed_settlement_and_separate_commission()
    {
        var fixture = Fixture(TradeOrderPositionType.Opening, 1, 100m, 2.50m);
        var batch = BrokerExecutionAccountingModel.Create(fixture.Input);
        batch.Items.Should().HaveCount(2);
        batch.Items[0].TransactionKind.Should().Be(LedgerTransactionKind.TradeSettlement);
        batch.Items[0].Amount.Should().Be(5_000m);
        batch.Items[0].MovementEvidence.Status.Should().Be(MovementStatus.Confirmed);
        batch.Items[1].TransactionKind.Should().Be(LedgerTransactionKind.Commission);
        batch.Items[1].Amount.Should().Be(2.50m);
        batch.Items.Select(x => x.Source.FillId).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Closing_fill_posts_signed_credit_and_realized_profit_from_exact_opening_basis()
    {
        var fixture = Fixture(TradeOrderPositionType.Closing, -1, 120m, 2.50m);
        var input = fixture.Input with { OpeningSignedSettlementByLeg = new Dictionary<Guid, decimal> { [fixture.LegId] = 5_000m } };
        var batch = BrokerExecutionAccountingModel.Create(input);
        batch.Items.Single(x => x.TransactionKind == LedgerTransactionKind.TradeSettlement).Amount.Should().Be(-6_000m);
        batch.Items.Single(x => x.TransactionKind == LedgerTransactionKind.RealizedPnl).Amount.Should().Be(1_000m);
        batch.Items.Single(x => x.TransactionKind == LedgerTransactionKind.Commission).Amount.Should().Be(2.50m);
    }

    [Theory]
    [InlineData(-1, 120, 122, 2100)]
    [InlineData(-1, 80, 82, -1900)]
    [InlineData(1, 80, 82, 1900)]
    [InlineData(1, 120, 122, -2100)]
    public void Split_closing_fills_consume_opening_basis_only_once_per_leg(
        int direction, decimal firstPrice, decimal secondPrice, decimal expectedProfit)
    {
        // Two contracts opened at 100, closed in separate one-contract fills.
        // A single per-leg opening basis must be consumed regardless of fragmentation.
        var fixture = Fixture(TradeOrderPositionType.Closing, direction * 2, firstPrice, 2.50m);
        var first = fixture.Input.Fills[0] with { SignedQuantity = direction };
        var second = first with { ExecutionFillId = Guid.NewGuid(), ExternalExecutionId = "EM-EXEC-2", Price = secondPrice };
        var input = fixture.Input with
        {
            Fills = [first, second],
            OpeningSignedSettlementByLeg = new Dictionary<Guid, decimal> { [fixture.LegId] = -direction * 10_000m }
        };
        var batch = BrokerExecutionAccountingModel.Create(input);
        batch.Items.Where(x => x.TransactionKind == LedgerTransactionKind.TradeSettlement).Sum(x => x.Amount)
            .Should().Be(direction * (firstPrice + secondPrice) * 50m);
        batch.Items.Where(x => x.TransactionKind == LedgerTransactionKind.Commission).Sum(x => x.Amount).Should().Be(5m);
        batch.Items.Single(x => x.TransactionKind == LedgerTransactionKind.RealizedPnl).Amount.Should().Be(expectedProfit);
        var reversed = BrokerExecutionAccountingModel.Create(input with { Fills = [second, first] });
        reversed.ManifestHash.Should().Be(batch.ManifestHash);
    }

    [Fact]
    public void Break_even_close_still_emits_realization_to_clear_existing_MTM()
    {
        var fixture = Fixture(TradeOrderPositionType.Closing, -1, 100m, 0m);
        var input = fixture.Input with { OpeningSignedSettlementByLeg = new Dictionary<Guid, decimal> { [fixture.LegId] = 5000m } };
        BrokerExecutionAccountingModel.Create(input).Items.Single(x => x.TransactionKind == LedgerTransactionKind.RealizedPnl)
            .Amount.Should().Be(0m);
    }

    [Fact]
    public void Missing_basis_or_unconfirmed_settlement_rule_fails_closed()
    {
        var fixture = Fixture(TradeOrderPositionType.Closing, -1, 120m, 0m);
        FluentActions.Invoking(() => BrokerExecutionAccountingModel.Create(fixture.Input)).Should().Throw<ArgumentException>();
        var broken = fixture.Input with
        {
            Configuration = fixture.Input.Configuration with
            {
                Rules = fixture.Input.Configuration.Rules.Select(x => x.Kind == LedgerTransactionKind.TradeSettlement
                    ? x with { RequiresConfirmedMovement = false } : x).ToArray()
            },
            OpeningSignedSettlementByLeg = new Dictionary<Guid, decimal> { [fixture.LegId] = 5_000m }
        };
        FluentActions.Invoking(() => BrokerExecutionAccountingModel.Create(broken)).Should().Throw<InvalidOperationException>();
    }

    [Theory][InlineData(1)][InlineData(-1)]
    public void Research_separate_execution_cost_posts_its_own_balanced_expense_and_preserves_broker_commission(int direction)
    {
        var f=Fixture(TradeOrderPositionType.Opening,direction,6000m,2.24m);
        var component=f.Input.Order.Components.Single();
        var input=f.Input with{IntradayFuturesVariationMargin=true,
            Configuration=f.Input.Configuration with{Rules=[..f.Input.Configuration.Rules,
                Rule(LedgerTransactionKind.OpeningBalance,2,4,false),Rule(LedgerTransactionKind.ModeledExecutionCost,3,2,true)]},
            Order=f.Input.Order with{BrokerEnvironment=BrokerEnvironment.Emulator,
                Components=[component with{Legs=component.Legs.Select(l=>l with{AssetFamily=TradeAssetFamily.Futures}).ToArray()}]},
            Fills=[f.Input.Fills[0] with{ModeledExecutionCostUsd=12.50m,
                ModeledExecutionCostProfile="Research.IBKR.LegacyDateFees.OneTickPerSide.SeparateCost.v1"}]};
        var batch=BrokerExecutionAccountingModel.Create(input);
        Assert.Equal(2.24m,batch.Items.Single(x=>x.TransactionKind==LedgerTransactionKind.Commission).Amount);
        var modeled=batch.Items.Single(x=>x.TransactionKind==LedgerTransactionKind.ModeledExecutionCost);
        Assert.Equal(12.50m,modeled.Amount);Assert.Equal("IFM-Research-ExecutionCost",modeled.Source.System);
        Assert.Contains(":modeled-execution-cost",modeled.Source.FillId);
        Assert.DoesNotContain(batch.Items,x=>x.TransactionKind==LedgerTransactionKind.TradeSettlement);
        var rule=input.Configuration.Rules.Single(r=>r.Kind==LedgerTransactionKind.ModeledExecutionCost);
        // Fixture rules have noncanonical placeholder hashes, as in the other model-only cases.
        var canonical=rule with{ContentHash=""};canonical=canonical with{ContentHash=FinancialCanonicalHash.Compute(canonical)};
        var posting=modeled with{PostingRule=new(){RuleId=canonical.RuleId,Version=canonical.Version,ContentHash=canonical.ContentHash}};
        var plan=LedgerPostingModel.Calculate(posting,canonical);
        Assert.True(plan.IsActualFinancialFact);Assert.Equal(12.50m,plan.Lines.Sum(l=>l.Debit));
        Assert.Equal(plan.Lines.Sum(l=>l.Debit),plan.Lines.Sum(l=>l.Credit));
        Assert.Throws<InvalidOperationException>(()=>BrokerExecutionAccountingModel.Create(input with{IntradayFuturesVariationMargin=false}));
        Assert.Throws<InvalidOperationException>(()=>BrokerExecutionAccountingModel.Create(input with{Configuration=input.Configuration with{Rules=input.Configuration.Rules.Where(r=>r.Kind!=LedgerTransactionKind.ModeledExecutionCost).ToArray()}}));
    }

    private static (BrokerExecutionAccountingInput Input, Guid LegId) Fixture(TradeOrderPositionType positionType,
        int signedQuantity, decimal price, decimal commission)
    {
        var now = new DateTime(2026, 9, 16, 14, 0, 0, DateTimeKind.Utc);
        var legId = Guid.NewGuid();
        var componentId = Guid.NewGuid();
        var rules = new[]
        {
            Rule(LedgerTransactionKind.TradeSettlement, 1, 2, true),
            Rule(LedgerTransactionKind.Commission, 3, 2, true),
            Rule(LedgerTransactionKind.RealizedPnl, 2, 4, true)
        };
        var configuration = new FinancialPostingConfiguration(11, 2, new FinancialAuthorityReference(), rules, true, DateOnly.FromDateTime(now));
        var order = new TradeOrderDefinition
        {
            Id = new(1, 2, 3),
            PositionType = positionType,
            ValueDate = DateOnly.FromDateTime(now),
            Components = [new TradeOrderComponentDefinition
            {
                ComponentId = componentId, ReservedTradeId = 4, StrategyKind = TradeStrategyKind.FuturesOutright,
                Legs = [new TradeLegDefinition { TradeLegId = legId, ContractId = "ES", SignedQuantity = signedQuantity, CashMultiplier = 50m }]
            }]
        };
        var fill = new ExecutionFillEvidence
        {
            ExecutionFillId = Guid.NewGuid(),
            ExecutionAttemptId = Guid.NewGuid(),
            ComponentId = componentId,
            TradeLegId = legId,
            ContractId = "ES",
            SignedQuantity = signedQuantity,
            Price = price,
            Commission = commission,
            FilledAtUtc = now,
            ExternalExecutionId = "EM-EXEC-1"
        };
        return (new(configuration, order, [fill], "EM-MOVEMENT-1", now.AddMilliseconds(1)), legId);
    }

    private static LedgerPostingRule Rule(LedgerTransactionKind kind, int debit, int credit, bool movement) =>
        new(Guid.NewGuid(), 1, $"{kind}-hash", kind, new(debit, 1), new(credit, 1), movement,
            kind == LedgerTransactionKind.RealizedPnl ? new(5, 1) : null,
            kind == LedgerTransactionKind.RealizedPnl ? new(6, 1) : null);
}
