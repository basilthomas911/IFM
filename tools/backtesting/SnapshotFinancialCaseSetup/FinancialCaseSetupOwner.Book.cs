using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Shared.Time;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.Identities;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace Ifm.SnapshotFinancialCaseSetup;

/// <summary>Run-owned coordinator over normal command/event-source owners.
/// Invoked explicitly after business readiness and before market admission.
/// Construction performs no business work and no Development data is copied.</summary>
public sealed partial class FinancialCaseSetupOwner(TimeProvider clock, FinancialCaseSetupSubject subject, IParameterSetsApi parameters, TomasAI.IFM.Shared.EventModelActor.Contracts.IActorService actors, TomasAI.IFM.Application.Storage.IDbContextFactory databases, TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction transactions, IPortfolioCommandApi portfolios, IPortfolioFundCommandApi funds,
    IPortfolioFinancialPolicyCommandApi policies, IPortfolioFinancialApi financial,
    IPortfolioEventStore sources, IPortfolioDbReadContext database, OwnedEmulatorOpeningCapitalAuthority openingAuthority)
{
    public static FinancialCaseOpeningGrant CreateGrant(FinancialCaseSetupInput input)
    {
        Validate(input);
        var b = input.Baseline;
        return new(b.Portfolio.PortfolioId, b.Ledger.BookId, b.Fund.FundId,
            b.Ledger.Book!.ExecutionAccountReference, "USD", input.InitialCapitalUsd, input.ValueDate,
            input.OpeningOperationId, input.OpeningSourceEventId, input.FrozenInputSha256, input.QualificationOperationId);
    }

    public async Task<FinancialCaseCommittedOpening> PrepareBookAsync(FinancialCaseSetupInput input, CancellationToken token)
    {
        Validate(input);
        subject.RequireCurrent(clock);
        if(!openingAuthority.IsBoundTo(subject,CreateGrant(input)))throw new InvalidDataException("FINANCIAL.SETUP.EXACT_OPENING_AUTHORITY_REQUIRED");
        if(input.Subject!=subject)throw new InvalidDataException("FINANCIAL.SETUP.SUBJECT_MISMATCH");
        var b = input.Baseline; var p = b.Portfolio.PortfolioId; var f = b.Fund.FundId;
        if (b.Portfolio.EffectiveFromUtc > clock.GetUtcNow().UtcDateTime || b.Envelope.ExpiresAtUtc <= clock.GetUtcNow().UtcDateTime)
            throw new InvalidDataException("BACKTEST.FINANCIAL.BASELINE_NOT_EFFECTIVE");
        var portfolioId = new PortfolioId(p); var fundId = new PortfolioFundId(p, f);
        Guid Operation(string step) => new(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"BacktestingFinancial.v1/{((IMessageFrameClockIdentity)clock).ClockDomainId}/{input.FrozenInputSha256}/{step}")).AsSpan(0, 16));
        var scope = new FinancialReadScope { PortfolioId = p, Access = new("Backtesting run preparation", ["PortfolioAdministrator"]) };
        // Create commands retain their original immutable input and idempotency
        // key, including after a lost acknowledgement or later state change.
        Require(await portfolios.CreatePortfolioAsync(b.Portfolio, Operation("portfolio"), token), "create Portfolio");
        await WaitAsync(async ct => (await sources.LoadPortfolioAsync(portfolioId, ct)).Current is not null, "Portfolio source", token);
        Require(await policies.CreatePolicyAsync(b.Policy, Operation("policy"), token), "create financial policy");
        await WaitAsync(async ct => (await sources.LoadPolicyAsync(new(p, b.Policy.PolicyId), ct)).Current is not null, "policy source", token);
        var portfolio = await sources.LoadPortfolioAsync(portfolioId, token);
        if (portfolio.Current!.ActivePolicyId == 0)
        {
            var policy = await sources.LoadPolicyAsync(new(p, b.Policy.PolicyId), token);
            Require(await policies.ActivateAndAssignAsync(new(p, b.Policy.PolicyId), b.Policy.PolicyVersion,
                policy.Revision, portfolio.Revision, token), "activate financial policy");
            await WaitAsync(async ct => (await sources.LoadPortfolioAsync(portfolioId, ct)).Current?.ActivePolicyId == b.Policy.PolicyId, "policy assignment", token);
        }
        portfolio = await sources.LoadPortfolioAsync(portfolioId, token);
        if (portfolio.Current!.ActivePolicyId != b.Policy.PolicyId || portfolio.Current.ActivePolicyVersion != b.Policy.PolicyVersion)
            throw new InvalidDataException("BACKTEST.FINANCIAL.POLICY_IDENTITY_MISMATCH");
        Require(await funds.CreateFundMandateAsync(b.Fund, Operation("fund"), token), "create Fund");
        await WaitAsync(async ct => (await sources.LoadFundAsync(fundId, ct)).Current is not null, "Fund source", token);
        if (!portfolio.FundIds.Contains(f))
        {
            Require(await portfolios.AddFundAsync(fundId, portfolio.Revision, token), "add Fund membership");
            await WaitAsync(async ct => (await sources.LoadPortfolioAsync(portfolioId, ct)).FundIds.Contains(f), "Fund membership", token);
        }
        foreach (var assignment in b.Assignments)
        {
            var fund = await sources.LoadFundAsync(fundId, token);
            var resolvedAssignment = assignment with { PortfolioVersion = portfolio.Current!.PortfolioVersion,
                FundMandateVersion = fund.Current!.FundMandateVersion };
            var existing = fund.Assignments.SingleOrDefault(value => value.TradeStrategyFamily?.CatalogDeployment == assignment.TradeStrategyFamily?.CatalogDeployment);
            if (existing is not null)
            {
                if (FinancialCanonicalHash.Compute(existing) != FinancialCanonicalHash.Compute(resolvedAssignment with { AssignmentVersion = existing.AssignmentVersion }))
                    throw new InvalidDataException("BACKTEST.FINANCIAL.ASSIGNMENT_MISMATCH");
                continue;
            }
            Require(await funds.AssignTradeTemplateAsync(resolvedAssignment with { AssignmentVersion = fund.Revision + 1 }, fund.Revision, token), "assign strategy deployment");
            await WaitAsync(async ct => (await sources.LoadFundAsync(fundId, ct)).Assignments.Any(value =>
                value.TradeStrategyFamily?.CatalogDeployment == assignment.TradeStrategyFamily?.CatalogDeployment), "deployment assignment", token);
        }
        portfolio = await sources.LoadPortfolioAsync(portfolioId, token);
        // Assigning the financial policy creates a new Portfolio definition.
        // Bind delegated authority to that committed definition, not the draft
        // creation version frozen in the capital-independent authoring recipe.
        var resolvedAllocation = b.Allocation with { PortfolioVersion = portfolio.Current!.PortfolioVersion };
        var allocation = portfolio.Allocations(f).SingleOrDefault();
        if (allocation is null)
        {
            Require(await portfolios.DelegateAllocationAsync(resolvedAllocation, portfolio.Revision, token), "delegate capital allocation");
            await WaitAsync(async ct => (await sources.LoadPortfolioAsync(portfolioId, ct)).Allocations(f).Count == 1, "allocation source", token);
        }
        else if (FinancialCanonicalHash.Compute(allocation) != FinancialCanonicalHash.Compute(resolvedAllocation))
            throw new InvalidDataException("BACKTEST.FINANCIAL.ALLOCATION_MISMATCH");
        portfolio = await sources.LoadPortfolioAsync(portfolioId, token);
        var resolvedEnvelope = b.Envelope with { PortfolioVersion = portfolio.Current!.PortfolioVersion };
        var envelope = portfolio.RiskEnvelopes(f).SingleOrDefault();
        if (envelope is null)
        {
            Require(await portfolios.DelegateRiskEnvelopeAsync(resolvedEnvelope, portfolio.Revision, token), "delegate risk envelope");
            await WaitAsync(async ct => (await sources.LoadPortfolioAsync(portfolioId, ct)).RiskEnvelopes(f).Count == 1, "envelope source", token);
        }
        else if (FinancialCanonicalHash.Compute(envelope) != FinancialCanonicalHash.Compute(resolvedEnvelope))
            throw new InvalidDataException("BACKTEST.FINANCIAL.ENVELOPE_MISMATCH");
        portfolio = await sources.LoadPortfolioAsync(portfolioId, token);
        if (portfolio.Current!.OperatingState == PortfolioOperatingState.Draft)
        {
            Require(await portfolios.ChangePortfolioStateAsync(portfolioId, portfolio.Revision, PortfolioOperatingState.Active, "Frozen Backtesting authority prepared", token), "activate Portfolio");
            await WaitAsync(async ct => (await sources.LoadPortfolioAsync(portfolioId, ct)).Current?.OperatingState == PortfolioOperatingState.Active, "active Portfolio", token);
        }
        var currentFund = await sources.LoadFundAsync(fundId, token);
        if (currentFund.Current!.OperatingState == FundOperatingState.Draft)
        {
            Require(await funds.ChangeFundStateAsync(fundId, currentFund.Revision, FundOperatingState.Active, "Frozen ES/Daily Backtesting authority prepared", token), "activate Fund");
            await WaitAsync(async ct => (await sources.LoadFundAsync(fundId, ct)).Current?.OperatingState == FundOperatingState.Active, "active Fund", token);
        }
        portfolio = await sources.LoadPortfolioAsync(portfolioId, token); currentFund = await sources.LoadFundAsync(fundId, token);
        if (portfolio.Current!.OperatingState != PortfolioOperatingState.Active || currentFund.Current!.OperatingState != FundOperatingState.Active)
            throw new InvalidDataException("BACKTEST.FINANCIAL.OPERATING_STATE_MISMATCH");
        var book = await database.ReadBookAsync(p, token);
        if (book is null)
        {
            var draft = b.Ledger with { Book = b.Ledger.Book! with { Funds = [new()
                { FundId = f, CanSpend = false, PortfolioStreamVersion = portfolio.Revision, FundStreamVersion = currentFund.Revision }] } };
            await ConfigureAsync(Operation("book"), 0, draft);
            book = await database.ReadBookAsync(p, token) ?? throw new InvalidDataException("BACKTEST.FINANCIAL.BOOK_NOT_COMMITTED");
        }
        if (book.BookId != b.Ledger.BookId || book.ExecutionAccountReference != b.Ledger.Book!.ExecutionAccountReference
            || book.Environment != "Emulator" || book.Currency != "USD" || book.Funds.Length != 1 || book.Funds[0].FundId != f)
            throw new InvalidDataException("BACKTEST.FINANCIAL.BOOK_IDENTITY_MISMATCH");
        var opening = await database.ReadOperationAsync<LedgerPostingCompletedEvent>(p, input.OpeningOperationId, cancellationToken: token);
        if (opening is null)
        {
            var configuration = await ConfigurationAsync();
            var rule = b.Ledger.Rules.Single(value => value.Kind == LedgerTransactionKind.OpeningBalance);
            var post = new PostFundTransactionCommand
            {
                CommandId = input.OpeningOperationId, OperationId = input.OpeningOperationId, PortfolioId = p, EntityId = new(p), PostEvents = true,
                Subject = new(ActorType.Command, PostFundTransactionCommand.Actor, PostFundTransactionCommand.Verb, p.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                CorrelationId = input.OpeningOperationId, CausationId = input.OpeningOperationId,
                RequestedAtUtc = clock.GetUtcNow().UtcDateTime, ExpiresAtUtc = b.Envelope.ExpiresAtUtc,
                ExpectedFinancialRevision = configuration.FinancialRevision, Access = scope.Access!,
                Body = new() { BookId = book.BookId, FundId = f, Amount = input.InitialCapitalUsd, Currency = "USD",
                    TransactionKind = LedgerTransactionKind.OpeningBalance, AccountingDate = input.ValueDate, ValueDate = input.ValueDate,
                    Description = "Explicit frozen Backtesting opening capital; no external cash movement",
                    PostingRule = new() { RuleId = rule.RuleId, Version = rule.Version, ContentHash = rule.ContentHash },
                    Source = new() { System = OwnedEmulatorOpeningCapitalAuthority.SourceSystem,
                        SourceEntityId = $"{subject.RunId:N}/{subject.ControlGeneration}", SourceEventId = input.OpeningSourceEventId,
                        SourceContentHash = input.FrozenInputSha256, OccurredAtUtc = clock.GetUtcNow().UtcDateTime } }
            };
            post = post with { InputSha256 = FinancialCanonicalHash.Request(post) }; MessageOrigins.ForPublication(post, clock);
            if (!openingAuthority.Allows(post, book, post.Body)) throw new InvalidOperationException("BACKTEST.FINANCIAL.OPENING_GRANT_MISMATCH");
            Require(await financial.PostAsync(post, token), "post explicit simulated opening capital");
            await WaitAsync(async ct => await database.ReadOperationAsync<LedgerPostingCompletedEvent>(p, input.OpeningOperationId, cancellationToken: ct) is not null, "opening receipt", token);
            opening = await database.ReadOperationAsync<LedgerPostingCompletedEvent>(p, input.OpeningOperationId, cancellationToken: token);
        }
        if (opening is not { Receipt.JournalId: { } journalId } || opening.ProjectionFacts is not { Items.Length: 1 } openingFacts
            || openingFacts.Items[0].Request.Amount != input.InitialCapitalUsd || opening.Receipt.Source.SourceContentHash != input.FrozenInputSha256)
            throw new InvalidDataException("BACKTEST.FINANCIAL.OPENING_RECEIPT_MISMATCH");
        var reconcileId = Operation("reconcile");
        if (!book.MigrationQualified)
        {
            if (await database.ReadOperationAsync<LedgerConfigurationCompletedEvent>(p, reconcileId, cancellationToken: token) is null)
                await ConfigureAsync(reconcileId, (await ConfigurationAsync()).FinancialRevision, new()
                { Action = LedgerConfigurationAction.Reconcile, BookId = book.BookId, SourceCut = openingAuthority.SourceCut, Reason = "Reconcile exact Backtesting opening source" });
            await ConfigureAsync(input.QualificationOperationId, (await ConfigurationAsync()).FinancialRevision, new()
            { Action = LedgerConfigurationAction.QualifyBacktestingBook, BookId = book.BookId, Book = book,
                ReconciliationId = reconcileId, SourceCut = openingAuthority.SourceCut, Reason = "Qualify exact reconciled Backtesting opening source" });
        }
        var ready = await ConfigurationAsync();
        if (ready.Value!.OperatingState == "NeedsRefresh")
        {
            var authority = await financial.PrepareFinancialAuthorityAsync(scope, new(true), token);
            Require(authority, "prepare current source-qualified financial authority");
            if (authority.Value?.Value is not { Draft: { } draft }) throw new InvalidDataException("BACKTEST.FINANCIAL.AUTHORITY_DRAFT_MISSING");
            await ConfigureAsync(Operation("authority"), authority.Value.FinancialRevision, draft with { Reason = "Enable source-qualified ES/Daily Backtesting spending" });
        }
        ready = await ConfigurationAsync();
        var balances = await financial.GetAccountBalancesAsync(scope with { FundId = f }, new(), token);
        Require(balances, "read actual opening cash");
        var cashAccount = b.Ledger.Accounts.Single(value => value.Category == "Cash").AccountId;
        var balance = balances.Value?.Value;
        var cash = balance?.Accounts.Where(value => value.AccountId == cashAccount && value.FundId == f && value.Currency == "USD").Sum(value => value.Balance);
        var qualifiedBook = await database.ReadBookAsync(p, token);
        if (ready.Value!.OperatingState != "Active" || balance is not { MigrationQualified: true, PendingWithdrawals: 0 }
            || cash != input.InitialCapitalUsd || qualifiedBook?.Funds.Single().CanSpend != true)
            throw new InvalidDataException("BACKTEST.FINANCIAL.INITIAL_AUTHORITY_NOT_READY");
        return new(p, f, book.BookId, balances.Value!.FinancialRevision, cash.Value, ready.Value.OperatingState, journalId, reconcileId);

        async Task<FinancialRead<FinancialLedgerConfiguration>> ConfigurationAsync()
        {
            var result = await financial.GetFinancialLedgerConfigurationAsync(scope, new(), token);
            Require(result, "read current financial configuration");
            return result.Value is { Status: FinancialReadStatus.Found, Value: not null } value ? value
                : throw new InvalidDataException("BACKTEST.FINANCIAL.CONFIGURATION_MISSING");
        }
        async Task ConfigureAsync(Guid operation, long revision, LedgerConfigurationRequest body)
        {
            if (await database.ReadOperationAsync<LedgerConfigurationCompletedEvent>(p, operation, cancellationToken: token) is not null) return;
            var command = new ConfigureLedgerCommand { CommandId = operation, OperationId = operation, PortfolioId = p, EntityId = new(p), PostEvents = true,
                Subject = new(ActorType.Command, ConfigureLedgerCommand.Actor, ConfigureLedgerCommand.Verb, p.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                CorrelationId = operation, CausationId = operation, RequestedAtUtc = clock.GetUtcNow().UtcDateTime,
                ExpiresAtUtc = b.Envelope.ExpiresAtUtc, ExpectedFinancialRevision = revision, Access = scope.Access!, Body = body };
            command = command with { InputSha256 = FinancialCanonicalHash.Request(command) }; MessageOrigins.ForPublication(command, clock);
            Require(await financial.ConfigureAsync(command, token), "configure " + body.Action);
            await WaitAsync(async ct => await database.ReadOperationAsync<LedgerConfigurationCompletedEvent>(p, operation, cancellationToken: ct) is not null,
                "configuration receipt " + body.Action, token);
        }
    }

    static void Require<T>(ServiceResult<T> result, string step)
    { if (!result.Success) throw new InvalidOperationException("BACKTEST.FINANCIAL.REJECTED:" + step + ":" + result.ErrorMessage); }

    static async Task WaitAsync(Func<CancellationToken, Task<bool>> predicate, string step, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try { while (!await predicate(deadline.Token)) await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, deadline.Token); }
        catch (OperationCanceledException error) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        { throw new TimeoutException("BACKTEST.FINANCIAL.PREPARATION_TIMEOUT:" + step, error); }
    }

    public static void Validate(FinancialCaseSetupInput input)
    {
        ArgumentNullException.ThrowIfNull(input); input.Subject.Validate();
        if(input.InitialCapitalUsd!=100000m||input.MarginPerContractUsd!=50000m||input.VariationReservePerContractUsd!=1000m||input.FeePerSideUsd!=1m)throw new InvalidDataException("FINANCIAL.SETUP.EXPLICIT_CONTROLLED_FUNDING_REQUIRED");
        var b = input.Baseline ?? throw new ArgumentException("Frozen financial baseline required.");
        var expected = Enum.GetValues<EsDailyStrategyKind>()
            .Select(EsDailyPolicyIds.ExecutionDeployment).ToHashSet();
        if (input.Version != 1 || input.ValueDate == default || input.InitialCapitalUsd <= 0
            || input.FrozenInputSha256 is not { Length: 64 } || !input.FrozenInputSha256.All(char.IsAsciiHexDigitLower)
            || input.BaselineSha256 != FinancialCanonicalHash.Compute(b)
            || new[] { input.OpeningOperationId, input.OpeningSourceEventId, input.QualificationOperationId }.Any(value => value == Guid.Empty)
            || new[] { input.OpeningOperationId, input.OpeningSourceEventId, input.QualificationOperationId }.Distinct().Count() != 3
            || b.Portfolio.Validate().Count != 0 || b.Policy.Validate().Count != 0 || b.Fund.Validate().Count != 0
            || b.Allocation.Validate().Count != 0 || b.Envelope.Validate().Count != 0 || b.Assignments.Length != expected.Count || b.Assignments.Any(value => value.Validate().Count != 0)
            || b.Portfolio.OperatingState != PortfolioOperatingState.Draft || b.Policy.OperatingState != PortfolioFinancialPolicyState.Draft || b.Fund.OperatingState != FundOperatingState.Draft
            || b.Fund.DecisionHorizon != "Daily" || !b.Fund.UnderlyingUniverse.SequenceEqual(new[] { "ES" }) || !b.Fund.EligibleAssetTypes.SequenceEqual(new[] { "Futures" })
            || b.Fund.TradingYear != input.ValueDate.Year
            || !expected.SetEquals(b.Assignments.Select(value => value.TradeStrategyFamily?.CatalogDeployment).OfType<TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogKey>())
            || !expected.SetEquals(b.Fund.PermittedTradeStrategyFamilies.Select(value => value.CatalogDeployment).OfType<TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogKey>())
            || !expected.SetEquals(b.Policy.TradeFamilyLimits.Select(value => value.CatalogDeployment).OfType<TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogKey>())
            || b.Fund.PermittedTradeStrategyFamilies.Count() != expected.Count || b.Policy.TradeFamilyLimits.Count() != expected.Count
            || b.Policy.CapitalBase != input.InitialCapitalUsd || b.Policy.MaximumMargin!=input.MarginPerContractUsd || b.Portfolio.BaseCurrency != "USD"
            || b.Policy.PortfolioId != b.Portfolio.PortfolioId || b.Fund.PortfolioId != b.Portfolio.PortfolioId
            || b.Allocation.PortfolioId != b.Portfolio.PortfolioId || b.Envelope.PortfolioId != b.Portfolio.PortfolioId
            || b.Allocation.FundId != b.Fund.FundId || b.Envelope.FundId != b.Fund.FundId || b.Assignments.Any(value => value.FundId != b.Fund.FundId || value.PortfolioId != b.Portfolio.PortfolioId)
            || b.Ledger.Action != LedgerConfigurationAction.CreateBook || b.Ledger.Book is not { Environment: "Emulator", MigrationQualified: false } book
            || book.PortfolioId != b.Portfolio.PortfolioId || book.BookId != b.Ledger.BookId || book.Funds.Length != 1 || book.Funds[0].FundId != b.Fund.FundId || book.Funds[0].CanSpend || book.DevelopmentQualificationsExempt
            || !b.Portfolio.BrokerAccountRefs.SequenceEqual(new[] { book.ExecutionAccountReference })
            || b.Ledger.PeriodStart > input.ValueDate || b.Ledger.PeriodEnd < input.ValueDate)
            throw new InvalidDataException("BACKTEST.FINANCIAL.FROZEN_INPUT_INVALID");
    }
}

