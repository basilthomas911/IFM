using FluentAssertions;
using TomasAI.IFM.Domain.Portfolio.Identity;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.OptionVolatility;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.OrderComposition;

public sealed class PortfolioOrderCompositionModelTests
{
    [Fact]
    public async Task Versioned_stop_admission_retains_original_stress_and_charges_exact_stop_costs_against_normal_limits()
    {
        var original = Request();
        var stop = new PortfolioFuturesStopRisk("ES.Daily.EntryStop.v1", 15, 50, 2, 25, 0, Guid.NewGuid(), 2, new('a',64));
        var component = original.Body.Components[0];
        var request = original with { Body = original.Body with { AssignedFundId=10, MaximumLoss=0, StressLoss=76042.50m,
            BrokerEnvironment=PortfolioBrokerEnvironment.Emulator, BrokerAccountAlias="DU1", FuturesStopRisk=stop,
            Components=[component with { Legs=[component.Legs[0] with { CashMultiplier=50 }] }] } };
        var funding=new PortfolioFuturesFunding(PortfolioFuturesFunding.Version,1,0,25000,25000,1,1000,
            stop.PolicyId,2,stop.PolicyHash,request.Body.EvidenceHash,"DU1",new(){EvidenceId=Guid.NewGuid(),Version=1,
                ContentHash=new('c',64),Source="IBKR-Emulator/GrossContractMargin/v1",Environment="Emulator",
                ObservedAtUtc=request.RequestedAtUtc,ValidUntilUtc=request.Body.ValidUntilUtc},"").Seal();
        request=request with{Body=request.Body with{FuturesFunding=funding,RequiredCapital=funding.TotalCashFundingUsd}};
        var book = Book(true) with { Environment="Emulator" };
        book = book with { Funds=book.Funds.Select(fund=>fund with { Deployments=fund.Deployments.Select(deployment=>deployment with { MaximumRiskPerTrade=1000 }).ToArray() }).ToArray() };
        var result = await PortfolioOrderCompositionModel.EvaluateAsync(request,book,2,Financial(book),new TestIdentityAllocator());
        result.TradeOrders.Should().ContainSingle();
        result.CapacityEffects.Should().ContainSingle();
        result.CapacityEffects[0].Exposures.Where(x=>x.Measure==CapacityMeasure.LossCharge).Should().OnlyContain(x=>x.Amount==777);
        request.Body.StressLoss.Should().Be(76042.50m);
        result.CapacityEffects[0].Exposures.Where(x=>x.Measure==CapacityMeasure.Margin).Should().OnlyContain(x=>x.Amount==25000);
        result.CapacityEffects[0].Exposures.Where(x=>x.Measure==CapacityMeasure.SettlementCash).Should().OnlyContain(x=>x.Amount==26001);
        var insufficient=Financial(book).Select(value=>value with{AvailableCash=26000}).ToArray();
        (await PortfolioOrderCompositionModel.EvaluateAsync(request,book,2,insufficient,new TestIdentityAllocator())).TradeOrders.Should().BeEmpty();
        var lowMargin=book with{Funds=book.Funds.Select(fund=>fund with{Limits=fund.Limits.Select(limit=>limit.Measure==CapacityMeasure.Margin?limit with{Maximum=24000}:limit).ToArray()}).ToArray()};
        (await PortfolioOrderCompositionModel.EvaluateAsync(request,lowMargin,2,Financial(lowMargin),new TestIdentityAllocator())).TradeOrders.Should().BeEmpty();
        foreach(var changed in new PortfolioFuturesFunding?[]{null,funding with{MarginRequirementUsd=1},(funding with{PolicyId=Guid.NewGuid()}).Seal(),(funding with{ExecutionAccount="foreign"}).Seal(),(funding with{Evidence=funding.Evidence with{ObservedAtUtc=request.RequestedAtUtc.AddTicks(1)}}).Seal()})
            await FluentActions.Awaiting(()=>PortfolioOrderCompositionModel.EvaluateAsync(request with{Body=request.Body with{FuturesFunding=changed}},book,2,Financial(book),new TestIdentityAllocator()).AsTask()).Should().ThrowAsync<ArgumentException>();
        var tighter = book with { Funds=book.Funds.Select(fund=>fund with { Deployments=fund.Deployments.Select(deployment=>deployment with { MaximumRiskPerTrade=500 }).ToArray() }).ToArray() };
        (await PortfolioOrderCompositionModel.EvaluateAsync(request,tighter,2,Financial(tighter),new TestIdentityAllocator())).TradeOrders.Should().BeEmpty();
        (await PortfolioOrderCompositionModel.EvaluateAsync(request with { Body=request.Body with { FuturesStopRisk=null, FuturesFunding=null } },book,2,Financial(book),new TestIdentityAllocator())).TradeOrders.Should().BeEmpty();
        var invalid=request with { Body=request.Body with { FuturesStopRisk=stop with { Multiplier=1 } } };
        await FluentActions.Awaiting(()=>PortfolioOrderCompositionModel.EvaluateAsync(invalid,book,2,Financial(book),new TestIdentityAllocator()).AsTask()).Should().ThrowAsync<ArgumentException>();
    }
    [Theory]
    [InlineData(null, 3)]
    [InlineData(11, 1)]
    [InlineData(999, 0)]
    public async Task Assigned_fund_limits_eligibility_without_falling_back_to_other_funds(int? fundId, int expectedOrders)
    {
        var original = Request();
        var request = original with { Body = original.Body with { AssignedFundId = fundId } };
        var book = Book(true, true, true);
        var identities = new TestIdentityAllocator();
        var result = await PortfolioOrderCompositionModel.EvaluateAsync(request, book, 2, Financial(book), identities);
        result.TradeOrders.Should().HaveCount(expectedOrders);
        identities.Allocations.Should().Be(expectedOrders * 2);
        if (fundId is { })
        {
            result.FundDecisions.Should().OnlyContain(value => value.FundId == fundId);
            result.TradeOrders.Should().OnlyContain(value => value.Id.FundId == fundId);
            result.CapacityEffects.Should().OnlyContain(value => value.FundId == fundId);
        }
    }

    [Fact]
    public async Task Disabled_assigned_fund_is_rejected_without_fanout_or_allocations()
    {
        var original = Request();
        var request = original with { Body = original.Body with { AssignedFundId = 11 } };
        var book = Book(true, false, true);
        var identities = new TestIdentityAllocator();
        var result = await PortfolioOrderCompositionModel.EvaluateAsync(request, book, 2, Financial(book), identities);
        result.TradeOrders.Should().BeEmpty();
        result.FundDecisions.Should().ContainSingle().Which.ReasonCode.Should().Be("FundSpendingDisabled");
        identities.Allocations.Should().Be(0);
    }

    [Fact]
    public async Task Assigned_fund_cannot_override_a_different_manual_setup_owner()
    {
        var original = Request();
        var request = original with { Body = original.Body with { AssignedFundId = 10,
            SetupTrade = new() { FundId = 11, OrderId = 100, TradeId = 200 } } };
        var book = Book(true, true);
        var identities = new TestIdentityAllocator();
        var result = await PortfolioOrderCompositionModel.EvaluateAsync(request, book, 2, Financial(book), identities);
        result.TradeOrders.Should().BeEmpty();
        result.CapacityEffects.Should().BeEmpty();
        identities.Allocations.Should().Be(0);
    }

    [Fact]
    public void Pure_assessment_keeps_shared_capacity_accounting_without_owning_orders_or_mutating_financial_inputs()
    {
        var request = Request();
        var book = Book(true, false, true);
        var financial = Financial(book);
        var originalCash = financial.Select(value => value.AvailableCash).ToArray();
        var result = PortfolioOrderCompositionModel.Assess(request, book, financial);
        result.Select(value => value.FundId).Should().Equal(10, 11, 12);
        result.Where(value => value.Accepted).Select(value => value.FundId).Should().Equal(10, 12);
        result.Where(value => value.Accepted).Should().OnlyContain(value => value.CapacityEffect != null && value.CapacityEffect.OrderId == 0);
        result.Where(value => !value.Accepted).Should().OnlyContain(value => value.CapacityEffect == null);
        financial.Select(value => value.AvailableCash).Should().Equal(originalCash);
        financial.Should().OnlyContain(value => value.Usage.Length == 0);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        FluentActions.Invoking(() => PortfolioOrderCompositionModel.Assess(request, book, financial, cancelled.Token))
            .Should().Throw<OperationCanceledException>();
    }

    [Fact]
    public async Task Trusted_development_manual_order_does_not_require_deployment_or_capacity_admission()
    {
        var original=Request();
        var request=original with { Body=original.Body with { Origin="DesktopTradeOrder",
            SetupTrade=new() { FundId=10,OrderId=100,TradeId=200 },
            BrokerEnvironment=PortfolioBrokerEnvironment.Emulator, DeploymentKey=default } };
        var book=Book(false) with { Environment="Emulator",DevelopmentQualificationsExempt=true };
        book=book with { Funds=book.Funds.Select(f=>f with { Deployments=[],Limits=[] }).ToArray() };
        var result=await PortfolioOrderCompositionModel.EvaluateAsync(request,book,7,[],new TestIdentityAllocator());
        result.TradeOrders.Should().ContainSingle();
        result.TradeOrders[0].Components[0].Legs.Should().BeEquivalentTo(request.Body.Components[0].Legs);
        result.CapacityEffects.Should().BeEmpty();
        var production=book with { DevelopmentQualificationsExempt=false };
        var act=async()=>await PortfolioOrderCompositionModel.EvaluateAsync(request,production,7,[],new TestIdentityAllocator());
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task Manual_setup_is_only_executed_by_its_owning_fund()
    {
        var original = Request();
        var request = original with { Body = original.Body with { SetupTrade = new() { OrderId = 100, TradeId = 200, FundId = 11 } } };
        var book = Book(true, true, true);
        var result = await PortfolioOrderCompositionModel.EvaluateAsync(request, book, 7, Financial(book), new TestIdentityAllocator());
        result.TradeOrders.Should().ContainSingle();
        result.TradeOrders.Single().Id.FundId.Should().Be(11);
        result.TradeOrders.Single().SetupTrade.Should().Be(request.Body.SetupTrade);
    }

    [Fact]
    public async Task Eligible_funds_each_receive_one_order_and_disabled_funds_are_preserved_as_decisions()
    {
        var request = Request();
        var book = Book(true, false, true);
        var result = await PortfolioOrderCompositionModel.EvaluateAsync(
            request, book, 7, Financial(book), new TestIdentityAllocator());
        result.Status.Should().Be(PortfolioOrderCompositionStatus.ExecuteTradeOrders);
        result.TradeOrders.Select(x => x.Id.FundId).Should().Equal(10, 12);
        result.FundDecisions.Should().HaveCount(3).And.ContainSingle(x => !x.Accepted && x.FundId == 11);
        result.TradeOrders.Should().OnlyContain(x => x.Id.OrderId > 0
            && x.Components.All(c => c.ReservedTradeId > 0));
        result.CapacityEffects.Should().HaveCount(2).And.OnlyContain(effect => effect.OrderId > 0
            && effect.Exposures.Length > 0 && effect.RequiredCash == 100);
    }

    [Fact]
    public async Task No_eligible_fund_returns_atomic_no_trade_result_with_empty_orders()
    {
        var identities = new TestIdentityAllocator();
        var book = Book(false, false);
        var result = await PortfolioOrderCompositionModel.EvaluateAsync(
            Request(), book, 9, Financial(book), identities);
        result.Status.Should().Be(PortfolioOrderCompositionStatus.NoTradeOrders);
        result.TradeOrders.Should().BeEmpty();
        result.FundDecisions.Should().OnlyContain(x => !x.Accepted);
        identities.Allocations.Should().Be(0);
    }

    [Fact]
    public async Task Accepted_funds_receive_sequence_allocated_order_and_trade_identities()
    {
        var identities = new TestIdentityAllocator(orderStart: 100, tradeStart: 200);
        var book = Book(true);
        var result = await PortfolioOrderCompositionModel.EvaluateAsync(
            Request(), book, 2, Financial(book), identities);
        result.TradeOrders.Single().Id.OrderId.Should().Be(101);
        result.TradeOrders.Single().Components.Single().ReservedTradeId.Should().Be(201);
        identities.Allocations.Should().Be(2);
    }

    [Fact]
    public async Task Approved_order_preserves_selected_market_adaptive_execution_profile()
    {
        var request = Request();
        request = request with
        {
            Body = request.Body with
            {
                BrokerOrderType = PortfolioBrokerOrderType.Market,
                BrokerAlgorithm = PortfolioBrokerAlgorithm.Adaptive
            }
        };

        var result = await PortfolioOrderCompositionModel.EvaluateAsync(
            request, Book(true), 2, Financial(Book(true)), new TestIdentityAllocator());

        result.TradeOrders.Single().BrokerOrderType.Should().Be(PortfolioBrokerOrderType.Market);
        result.TradeOrders.Single().BrokerAlgorithm.Should().Be(PortfolioBrokerAlgorithm.Adaptive);
    }

    [Fact]
    public async Task Approved_order_and_receipt_preserve_exact_volatility_evidence()
    {
        var request = Request();
        var evidence = VolatilityEvidence(request.RequestedAtUtc);
        request = request with { Body = request.Body with { VolatilityEvidence = evidence } };

        var result = await PortfolioOrderCompositionModel.EvaluateAsync(
            request, Book(true), 2, Financial(Book(true)), new TestIdentityAllocator());

        result.VolatilityEvidence.Should().Be(evidence);
        result.TradeOrders.Single().VolatilityEvidence.Should().Be(evidence);
        result.TradeOrders.Single().VolatilityEvidence!.Snapshot!.SnapshotId.Should().Be("portfolio-snapshot");
        result.TradeOrders.Single().VolatilityEvidence!.Snapshot!.SnapshotDigest.Should().Be(new string('d', 64));
    }

    [Fact]
    public async Task Invalid_or_unqualified_input_is_rejected_without_a_partial_result()
    {
        var invalid = Request() with { Body = Request().Body with { Components = [] } };
        await FluentActions.Awaiting(() => PortfolioOrderCompositionModel.EvaluateAsync(
            invalid, Book(true), 1, Financial(Book(true)), new TestIdentityAllocator()).AsTask()).Should().ThrowAsync<ArgumentException>();
        await FluentActions.Awaiting(() => PortfolioOrderCompositionModel.EvaluateAsync(
            Request(), Book(true) with { MigrationQualified = false }, 1,
            Financial(Book(true)), new TestIdentityAllocator()).AsTask()).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Unassigned_deployment_rejects_the_fund_without_allocating_ids()
    {
        var identities = new TestIdentityAllocator();
        var request = Request();
        var other = new CatalogKey(StrategyCatalogKind.Deployment, Guid.NewGuid(), 1);
        request = request with { Body = request.Body with { DeploymentKey = other } };

        var result = await PortfolioOrderCompositionModel.EvaluateAsync(
            request, Book(true), 2, Financial(Book(true)), identities);

        result.Status.Should().Be(PortfolioOrderCompositionStatus.NoTradeOrders);
        result.FundDecisions.Single().ReasonCode.Should().Be("StrategyDeploymentNotAssigned");
        identities.Allocations.Should().Be(0);
    }

    [Fact]
    public async Task Per_deployment_risk_limit_rejects_before_allocating_ids()
    {
        var identities = new TestIdentityAllocator();
        var request = Request();
        request = request with { Body = request.Body with { RequiredCapital = 101, MaximumLoss = 101 } };
        var book = Book(true);
        book = book with
        {
            Funds = book.Funds.Select(fund => fund with
            {
                Deployments = fund.Deployments.Select(deployment => deployment with
                { MaximumRiskPerTrade = 100 }).ToArray()
            }).ToArray()
        };

        var result = await PortfolioOrderCompositionModel.EvaluateAsync(request, book, 2, Financial(book), identities);

        result.Status.Should().Be(PortfolioOrderCompositionStatus.NoTradeOrders);
        result.FundDecisions.Single().ReasonCode.Should().Be("MaximumRiskPerTradeExceeded");
        identities.Allocations.Should().Be(0);
    }

    [Fact]
    public async Task Insufficient_fund_cash_rejects_without_ids_or_capacity_effects()
    {
        var identities = new TestIdentityAllocator();
        var book = Book(true);

        var result = await PortfolioOrderCompositionModel.EvaluateAsync(
            Request(), book, 2, [new(book.Funds[0].FundId, 99, [])], identities);

        result.Status.Should().Be(PortfolioOrderCompositionStatus.NoTradeOrders);
        result.FundDecisions.Single().ReasonCode.Should().Be("InsufficientCash");
        result.CapacityEffects.Should().BeEmpty();
        identities.Allocations.Should().Be(0);
    }

    [Fact]
    public async Task Portfolio_capacity_is_shared_across_funds_accepted_in_the_same_atomic_decision()
    {
        var identities = new TestIdentityAllocator();
        var book = Book(true, true) with
        {
            Funds = Book(true, true).Funds.Select(fund => fund with
            {
                Limits = fund.Limits.Select(limit => limit.ScopeKind == CapacityScopeKind.Portfolio
                    && limit.Measure == CapacityMeasure.SettlementCash ? limit with { Maximum = 150 } : limit).ToArray()
            }).ToArray()
        };

        var result = await PortfolioOrderCompositionModel.EvaluateAsync(
            Request(), book, 2, Financial(book), identities);

        result.TradeOrders.Should().ContainSingle().Which.Id.FundId.Should().Be(10);
        result.FundDecisions.Single(decision => decision.FundId == 11).ReasonCode.Should().Be("CapacityExceeded");
        identities.Allocations.Should().Be(2);
    }

    static EvaluatePortfolioOrderCompositionCommand Request()
    {
        var now = new DateTime(2026, 9, 12, 14, 0, 0, DateTimeKind.Utc);
        return new()
        {
            CommandId = Guid.NewGuid(),
            OperationId = Guid.NewGuid(),
            PortfolioId = 1,
            EntityId = new(1, Guid.NewGuid()),
            RequestedAtUtc = now,
            ExpiresAtUtc = now.AddMinutes(1),
            InputSha256 = new('a', 64),
            Body = new()
            {
                CompositionId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
                WorkflowId = Guid.NewGuid(),
                DecisionHorizon = "Daily",
                StrategyKind = PortfolioExecutionStrategyKind.FuturesOutright,
                PositionType = PortfolioExecutionPositionType.Opening,
                ValueDate = DateOnly.FromDateTime(now),
                ValidUntilUtc = now.AddMinutes(1),
                Origin = "ITI",
                EvidenceHash = new('b', 64),
                DeploymentKey = new(StrategyCatalogKind.Deployment,
                    Guid.Parse("22222222-2222-2222-2222-222222222222"), 1),
                ProductSymbol = "ES",
                ProductExchange = "XCME",
                ProductCurrency = "USD",
                RequiredCapital = 100,
                MaximumLoss = 100,
                StressLoss = 100,
                Notional = 1000,
                Components = [new() { ComponentId=Guid.NewGuid(),StrategyKind=PortfolioExecutionStrategyKind.FuturesOutright,
                    Legs=[new() { TradeLegId=Guid.NewGuid(),ContractId="ESZ6",AssetFamily=PortfolioExecutionAssetFamily.Futures,SignedQuantity=1,ContractKey="ESZ6" }] }]
            }
        };
    }

    static VolatilityWorkflowInput VolatilityEvidence(DateTime at) => new()
    {
        Dependency = new(1, "portfolio-volatility", "v1", new("ES-ATM-30D", "method-v1"),
            "metric-v1", VolatilityDependencyRequirement.Required),
        FreshnessStatus = VolatilityFreshnessStatus.Accepted,
        EvaluatedAtUtc = new DateTimeOffset(at),
        QualificationReasonCode = "VOL.ACCEPTED",
        Snapshot = new(1, "portfolio-snapshot", new string('d', 64), new("ES-ATM-30D", "method-v1"),
            "metric-v1", DateOnly.FromDateTime(at), "daily-close", .25m,
            VolatilityValueUnit.AnnualDecimal, 60m, VolatilityMetricStatus.Qualified, 65m,
            VolatilityMetricStatus.Qualified, VolatilityMetricUnit.PercentagePoints0To100, .1m, .3m,
            6, 0, 10, 10, 1m, DateOnly.FromDateTime(at).AddDays(-14), DateOnly.FromDateTime(at).AddDays(-1),
            ["source"], new string('s', 64), "calculator-v1", new DateTimeOffset(at.AddMinutes(-4)),
            new DateTimeOffset(at.AddMinutes(-3)), new DateTimeOffset(at.AddMinutes(-2)),
            new DateTimeOffset(at.AddMinutes(-1)))
    };

    static FinancialBookConfiguration Book(params bool[] enabled) => new()
    {
        PortfolioId = 1,
        BookId = 1,
        AccountingEntityId = Guid.NewGuid(),
        ExecutionAccountReference = "DU1",
        Environment = "Dev",
        MigrationQualified = true,
        Funds = enabled.Select((value, index) => new FinancialFundAuthority
        {
            FundId = 10 + index,
            CanSpend = value,
            Limits = Limits(CapacityScopeKind.Portfolio, FinancialScopeKeys.Portfolio(1))
                .Concat(Limits(CapacityScopeKind.Fund, FinancialScopeKeys.Fund(10 + index))).ToArray(),
            Deployments = [new FinancialDeploymentAuthority(
                new FinancialAuthorityReference
                {
                    DeploymentKey=new(StrategyCatalogKind.Deployment,
                        Guid.Parse("22222222-2222-2222-2222-222222222222"),1),
                    ValidUntilUtc=new DateTime(2027,1,1,0,0,0,DateTimeKind.Utc)
                }, Limits(CapacityScopeKind.Deployment,FinancialScopeKeys.Deployment(new(StrategyCatalogKind.Deployment,
                    Guid.Parse("22222222-2222-2222-2222-222222222222"),1))), 0)]
        }).ToArray()
    };

    static PortfolioFundFinancialSnapshot[] Financial(FinancialBookConfiguration book) =>
        book.Funds.Select(fund => new PortfolioFundFinancialSnapshot(fund.FundId, 1_000_000m, [])).ToArray();

    static CapacityLimit[] Limits(CapacityScopeKind scope, string key) =>
    [
        new(scope,key,CapacityMeasure.SettlementCash,CapacityUnit.Usd,1_000_000m),
        new(scope,key,CapacityMeasure.LossCharge,CapacityUnit.Usd,1_000_000m),
        new(scope,key,CapacityMeasure.Margin,CapacityUnit.Usd,1_000_000m),
        new(scope,key,CapacityMeasure.GrossNotional,CapacityUnit.Usd,10_000_000m),
        new(scope,key,CapacityMeasure.PositionSlots,CapacityUnit.Positions,100),
        new(scope,key,CapacityMeasure.GrossContracts,CapacityUnit.Contracts,100)
    ];

    sealed class TestIdentityAllocator(int orderStart = 0, int tradeStart = 0) : IPortfolioBusinessIdAllocator
    {
        int order = orderStart;
        int trade = tradeStart;
        public int Allocations { get; private set; }
        public ValueTask<int> AllocateOrderIdAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Allocations++;
            return ValueTask.FromResult(++order);
        }
        public ValueTask<int> AllocateTradeIdAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Allocations++;
            return ValueTask.FromResult(++trade);
        }
        public ValueTask<Domain.Portfolio.Shared.Identities.PortfolioId> AllocatePortfolioIdAsync(
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<int> AllocateFundIdAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
