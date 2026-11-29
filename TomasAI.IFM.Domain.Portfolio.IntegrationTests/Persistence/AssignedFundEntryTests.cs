using FluentAssertions;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Repository;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

public sealed partial class PortfolioOrderCompositionIntegrationTests
{
    [Fact]
    public async Task Assigned_fund_is_the_only_durable_order_and_duplicate_retries_keep_its_original_scope()
    {
        await InitializePortfolioSchema();
        var book = await CreateOrderBook(value => value with { Funds = [value.Funds[0],
            value.Funds[0] with { FundId = value.Funds[0].FundId + 1, CanSpend = false }] });
        var request = Request(book);
        request = request with { Body = request.Body with { AssignedFundId = book.Funds[0].FundId } };
        request = request with { InputSha256 = FinancialCanonicalHash.Request(request) };
        var store = new PortfolioOrderCompositionStore(Transactions());
        var first = await EvaluateAsync(store, request);
        var duplicate = await store.EvaluateAsync(request, (_, _, _, _, _) => throw new InvalidOperationException("Must use committed receipt"));
        duplicate.Id.Should().Be(first.Id);
        first.Receipt.TradeOrders.Should().ContainSingle().Which.Id.FundId.Should().Be(book.Funds[0].FundId);
        first.Receipt.FundDecisions.Should().ContainSingle().Which.FundId.Should().Be(book.Funds[0].FundId);
        (await EntryCounts(request)).Should().Be((1L, 1L, 1L));
        var changed = request with { Body = request.Body with { AssignedFundId = book.Funds[1].FundId } };
        changed = changed with { InputSha256 = FinancialCanonicalHash.Request(changed) };
        var error = await FluentActions.Awaiting(() => EvaluateAsync(store, changed))
            .Should().ThrowAsync<FinancialOperationException>();
        error.Which.Code.Should().Be(FinancialReasons.RequestMismatch);
        (await EntryCounts(request)).Should().Be((1L, 1L, 1L));
    }

    [Fact]
    public async Task Entry_commit_rechecks_assignment_even_if_a_mismatched_approval_has_a_valid_fingerprint()
    {
        await InitializePortfolioSchema();
        var book = await CreateOrderBook();
        var store = new PortfolioOrderCompositionStore(Transactions());
        var approval = await PrepareApproval(store, book);
        var request = approval.Request with { Body = approval.Request.Body with { AssignedFundId = book.Funds[0].FundId + 1 } };
        request = request with { InputSha256 = FinancialCanonicalHash.Request(request) };
        approval = (approval with { Request = request }).Seal();
        approval.HasValidFingerprint().Should().BeTrue();
        await FluentActions.Awaiting(() => store.CommitApprovedAsync(approval, new TestIdentityAllocator(request.OperationId)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("ENTRY.APPROVAL.FUND_SCOPE");
        (await EntryCounts(request)).Should().Be((0L, 0L, 0L));
    }
}
