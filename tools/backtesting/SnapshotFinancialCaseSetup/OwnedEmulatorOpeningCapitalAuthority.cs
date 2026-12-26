using TomasAI.IFM.Shared.Time;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;

namespace Ifm.SnapshotFinancialCaseSetup;

/// <summary>Exact frozen input for one run-owned accounting book. The host
/// supplies it after normal Portfolio/Fund/book creation; there are no numeric defaults.</summary>
public sealed record FinancialCaseOpeningGrant(int PortfolioId, int BookId, int FundId,
    string AccountAlias, string Currency, decimal Amount, DateOnly ValueDate,
    Guid OperationId, Guid SourceEventId, string FrozenInputSha256, Guid QualificationOperationId = default);

/// <summary>Authorizes only the exact configured simulated opening source in
/// its live causal frame. Original accounting history and live/development
/// authority remain outside this capability.</summary>
public sealed class OwnedEmulatorOpeningCapitalAuthority : IBacktestingOpeningCapitalAuthority
{
    readonly TimeProvider clock;
    readonly FinancialCaseSetupSubject subject;
    readonly FinancialCaseOpeningGrant grant;
    readonly string sourceEntity;
    public const string SourceSystem = "BacktestingOpeningCapital";
    public Guid OpeningOperationId => grant.OperationId;
    public bool IsBoundTo(FinancialCaseSetupSubject candidate,FinancialCaseOpeningGrant expected)=>subject==candidate&&grant==expected;

    public OwnedEmulatorOpeningCapitalAuthority(TimeProvider clock, FinancialCaseSetupSubject subject, FinancialCaseOpeningGrant grant)
    {
        ArgumentNullException.ThrowIfNull(clock); ArgumentNullException.ThrowIfNull(subject); ArgumentNullException.ThrowIfNull(grant);
        subject.Validate();
        if (clock is not IMessageFrameClockIdentity actual || actual.RunId != subject.RunId || actual.Generation != subject.ClockGeneration || grant.PortfolioId <= 0 || grant.BookId <= 0 || grant.FundId <= 0
            || string.IsNullOrWhiteSpace(grant.AccountAlias) || grant.Currency != "USD" || grant.Amount != 100000m
            || grant.ValueDate == default || grant.OperationId == Guid.Empty || grant.SourceEventId == Guid.Empty || grant.QualificationOperationId==Guid.Empty
            || new[]{grant.OperationId,grant.SourceEventId,grant.QualificationOperationId}.Distinct().Count()!=3
            || grant.FrozenInputSha256 is not { Length: 64 } || !grant.FrozenInputSha256.All(char.IsAsciiHexDigitLower))
            throw new ArgumentException("Exact run-bound USD opening capital inputs are required.", nameof(grant));
        this.clock = clock; this.subject = subject; this.grant = grant;
        sourceEntity = $"{subject.RunId:N}/{subject.ControlGeneration}";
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
        if(clock is not IMessageFrameClockIdentity actual || actual.RunId!=subject.RunId || actual.Generation!=subject.ClockGeneration || actual.ReplayFrameId is not{} frame || frame==Guid.Empty)return false;
        var origin = MessageOrigins.Get(request);
        return request.PortfolioId == grant.PortfolioId && origin is not null && origin.RunId == subject.RunId
            && origin.Generation == subject.ClockGeneration && origin.ClockDomainId == ((IMessageFrameClockIdentity)clock).ClockDomainId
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
