using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Exact frozen input for one run-owned accounting book. The host
/// supplies it after normal Portfolio/Fund/book creation; there are no numeric defaults.</summary>
public sealed record ReplayOpeningCapitalGrant(int PortfolioId, int BookId, int FundId,
    string AccountAlias, string Currency, decimal Amount, DateOnly ValueDate,
    Guid OperationId, Guid SourceEventId, string FrozenInputSha256, Guid QualificationOperationId = default);

/// <summary>Authorizes only the exact configured simulated opening source in
/// its live causal frame. Original accounting history and live/development
/// authority remain outside this capability.</summary>
public sealed class ReplayOpeningCapitalAuthority : IBacktestingOpeningCapitalAuthority
{
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalBarrier barrier;
    readonly ReplayOpeningCapitalGrant grant;
    readonly string sourceEntity;
    public const string SourceSystem = "BacktestingOpeningCapital";
    public Guid OpeningOperationId => grant.OperationId;

    public ReplayOpeningCapitalAuthority(ReplayTimeProvider clock, ReplayCausalBarrier barrier, ReplayOpeningCapitalGrant grant)
    {
        ArgumentNullException.ThrowIfNull(clock); ArgumentNullException.ThrowIfNull(barrier); ArgumentNullException.ThrowIfNull(grant);
        if (clock.Identity != barrier.Identity || grant.PortfolioId <= 0 || grant.BookId <= 0 || grant.FundId <= 0
            || string.IsNullOrWhiteSpace(grant.AccountAlias) || grant.Currency != "USD" || grant.Amount <= 0
            || grant.ValueDate == default || grant.OperationId == Guid.Empty || grant.SourceEventId == Guid.Empty
            || grant.FrozenInputSha256 is not { Length: 64 } || !grant.FrozenInputSha256.All(char.IsAsciiHexDigitLower))
            throw new ArgumentException("Exact run-bound USD opening capital inputs are required.", nameof(grant));
        this.clock = clock; this.barrier = barrier; this.grant = grant;
        sourceEntity = $"{clock.Identity.RunId:N}/{clock.Identity.Generation}";
    }

    public bool Allows(IFinancialRequest request, FinancialBookConfiguration book, LedgerPostingRequest posting)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(book); ArgumentNullException.ThrowIfNull(posting);
        return HasCurrentOrigin(request) && request.OperationId == grant.OperationId
            && MatchesBook(book) && MatchesPosting(posting);
    }

    public bool AllowsQualification(ConfigureLedgerCommand request, FinancialBookConfiguration book, LedgerPostingCompletedEvent opening)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(book); ArgumentNullException.ThrowIfNull(opening);
        return grant.QualificationOperationId != Guid.Empty && request.OperationId == grant.QualificationOperationId
            && HasCurrentOrigin(request) && MatchesBook(book)
            && request.Body.Action == LedgerConfigurationAction.QualifyBacktestingBook
            && request.Body.SourceCut == SourceCut
            && opening.OperationId == grant.OperationId && opening.PortfolioId == grant.PortfolioId
            && opening.Receipt is { JournalId: not null } receipt && receipt.FundId == grant.FundId
            && receipt.BookId == grant.BookId && receipt.Source.SourceEventId == grant.SourceEventId
            && opening.ProjectionFacts is { Items.Length: 1 } facts && MatchesPosting(facts.Items[0].Request);
    }

    public string SourceCut => $"BacktestingOpeningCapital:{sourceEntity}:{grant.OperationId:N}:{grant.FrozenInputSha256}";

    bool HasCurrentOrigin(IFinancialRequest request)
    {
        if (clock.ReplayFrameId is not { } frame) return false;
        barrier.RequireFrame(clock.Identity, frame);
        var origin = MessageOrigins.Get(request);
        return request.PortfolioId == grant.PortfolioId && origin is not null && origin.RunId == clock.Identity.RunId
            && origin.Generation == clock.WorkerGenerationId && origin.ClockDomainId == clock.ClockDomainId
            && origin.ReplayFrameId == frame && origin.OriginatedAtUtc <= clock.GetUtcNow();
    }

    bool MatchesBook(FinancialBookConfiguration book) => book.PortfolioId == grant.PortfolioId && book.BookId == grant.BookId && book.Currency == grant.Currency
            && book.ExecutionAccountReference == grant.AccountAlias && book.Environment == "Emulator"
            && book.Funds.Length == 1 && book.Funds[0].FundId == grant.FundId;

    bool MatchesPosting(LedgerPostingRequest posting) => posting.TransactionKind == LedgerTransactionKind.OpeningBalance && posting.BookId == grant.BookId
            && posting.FundId == grant.FundId && posting.Currency == grant.Currency && posting.Amount == grant.Amount
            && posting.ValueDate == grant.ValueDate && posting.AccountingDate == grant.ValueDate
            && posting.Source.System == SourceSystem && posting.Source.SourceEntityId == sourceEntity
            && posting.Source.SourceEventId == grant.SourceEventId && posting.Source.SourceContentHash == grant.FrozenInputSha256
            && posting.Source.OrderId is null && posting.Source.TradeId is null && posting.Source.FillId is null
            && posting.CapacityReservationId is null && posting.RelatedJournalId is null && posting.CounterpartyFundId is null;
}
