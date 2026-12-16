using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

public sealed record ReplayFinancialAuthorityRenewal(DateOnly ValueDate, DateTime PreparedAtUtc, Guid OperationId,
    long PriorFinancialRevision, long FinancialRevision, DateTime ValidUntilUtc, string SourceWatermark);

/// <summary>Run-owned logical maintenance of ordinary, source-revalidated financial
/// authority. It never imports capital, posts journals or extends an authority TTL.</summary>
public sealed class ReplayFinancialAuthorityMaintenance(ReplayTimeProvider clock, ReplayCausalBarrier barrier,
    IPortfolioFinancialApi financial, IPortfolioDbReadContext database, EmulatorLedger emulator,
    IEmulatorLedgerStore emulatorStore) : IAsyncDisposable
{
    public const string Owner = "Backtesting.FinancialAuthorityMaintenance.v1";
    public const string AuditReason = "Renew source-qualified Backtesting financial authority from current committed ledger and Portfolio/Fund policy evidence.";
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    readonly object gate = new();
    readonly CancellationTokenSource lifetime = new();
    IDisposable? schedule;
    ReplayPortfolioFinancialInput? input;
    Func<DateOnly>? currentValueDate;
    Task? active;
    ConfigureLedgerCommand? pending;
    Guid? completedFrame;
    bool disposed;
    EsDailyExecutionGrant? standingGrant;
    Func<CancellationToken,Task>? reconcileExecution;
    public long StandingGrantValidations { get; private set; }
    public ReplayFinancialAuthorityRenewal? LastRenewal { get; private set; }
    public long Renewals { get; private set; }

    /// <summary>Registers actual awaited logical work before Ready; construction
    /// and registration themselves perform no financial business processing.</summary>
    public void Start(ReplayPortfolioFinancialInput value, ReplayBusinessScheduler scheduler, Func<DateOnly> valueDate,
        EsDailyExecutionGrant? standingGrant = null, Func<CancellationToken,Task>? reconcileExecution = null)
    {
        ReplayPortfolioFinancialPreparation.Validate(value); ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(valueDate);
        if (!ReferenceEquals(scheduler.BusinessClock, clock)) throw new InvalidOperationException("BACKTEST.FINANCIAL.AUTHORITY_CLOCK_MISMATCH");
        if ((standingGrant is null) != (reconcileExecution is null))
            throw new InvalidOperationException("BACKTEST.FINANCIAL.EXECUTION_ACCOUNTING_BINDING_REQUIRED");
        if (standingGrant is not null && (value.Baseline.Assignments.Length != 4 || standingGrant.CommittedEventId <= 0 ||
            standingGrant.PortfolioId != value.Baseline.Portfolio.PortfolioId || standingGrant.FundId != value.Baseline.Fund.FundId ||
            standingGrant.BookId != value.Baseline.Ledger.BookId || standingGrant.AccountAlias != value.Baseline.Ledger.Book!.ExecutionAccountReference))
            throw new InvalidOperationException("BACKTEST.FINANCIAL.STANDING_GRANT_SCOPE_MISMATCH");
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (schedule is not null) throw new InvalidOperationException("BACKTEST.FINANCIAL.AUTHORITY_ALREADY_SCHEDULED");
            input = value; currentValueDate = valueDate;
            this.standingGrant=standingGrant;
            this.reconcileExecution=reconcileExecution;
            schedule = scheduler.Schedule(Owner, Interval, Interval, token => new(RefreshAsync(token)));
        }
    }

    public Task RefreshAsync(CancellationToken token)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (input is null || currentValueDate is null) throw new InvalidOperationException("BACKTEST.FINANCIAL.AUTHORITY_NOT_SCHEDULED");
            if (active is { IsCompleted: false }) throw new InvalidOperationException("BACKTEST.FINANCIAL.AUTHORITY_CONCURRENT_REFRESH");
            return active = RefreshCoreAsync(input, currentValueDate(), token);
        }
    }

    async Task RefreshCoreAsync(ReplayPortfolioFinancialInput value, DateOnly date, CancellationToken token)
    {
        using var joined = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        token = joined.Token; token.ThrowIfCancellationRequested();
        if (clock.ReplayFrameId is not { } frame) throw new InvalidOperationException("BACKTEST.FINANCIAL.AUTHORITY_FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity, frame);
        if (date != TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(clock.GetUtcNow()))
            throw new InvalidOperationException("BACKTEST.FINANCIAL.AUTHORITY_VALUE_DATE_MISMATCH");
        if (completedFrame == frame) return;
        // A native quote can fill between periodic monitor ticks. Join its real accounting before comparing cash.
        if (reconcileExecution is not null) await reconcileExecution(token).ConfigureAwait(false);
        var now = clock.GetUtcNow().UtcDateTime;
        var baseline = value.Baseline; var portfolioId = baseline.Portfolio.PortfolioId; var fundId = baseline.Fund.FundId;
        var scope = new FinancialReadScope { PortfolioId = portfolioId, Access = new("Backtesting run authority maintenance", ["PortfolioAdministrator"]) };
        var book = await database.ReadBookAsync(portfolioId, token).ConfigureAwait(false)
            ?? throw new InvalidDataException("BACKTEST.FINANCIAL.AUTHORITY_BOOK_MISSING");
        if (!book.MigrationQualified || book.BookId != baseline.Ledger.BookId || book.AccountingEntityId != baseline.Ledger.Book!.AccountingEntityId
            || book.ExecutionAccountReference != baseline.Ledger.Book.ExecutionAccountReference || book.Environment != "Emulator"
            || book.Currency != "USD" || book.Funds.Length != 1 || book.Funds[0].FundId != fundId)
            throw new InvalidDataException("BACKTEST.FINANCIAL.AUTHORITY_BOOK_MISMATCH");
        var broker = emulator.Snapshot(); var persisted = emulatorStore.Load();
        if (persisted is null || !broker.Complete || emulator.HasPendingCommit || !broker.NewRiskAllowed
            || broker.AccountAlias != book.ExecutionAccountReference || broker.Currency != book.Currency
            || persisted.AccountAlias != broker.AccountAlias || persisted.Cash != broker.CashBalance
            || persisted.Generation != broker.Generation || persisted.CommitRevision != broker.SourceSequence
            || broker.AsOfUtc != now)
            throw new InvalidDataException("BACKTEST.FINANCIAL.AUTHORITY_BROKER_UNAVAILABLE");
        var balances = await financial.GetAccountBalancesAsync(scope with { FundId = fundId }, new(), token).ConfigureAwait(false);
        Require(balances, "balances");
        var observed = balances.Value!;
        var cashAccount = baseline.Ledger.Accounts.Single(account => account.Category == "Cash").AccountId;
        if (observed.Status != FinancialReadStatus.Found || observed.Value is not { MigrationQualified: true } balance
            || balance.BookId != book.BookId || observed.ObservedAtUtc != now
            || balance.Accounts.Count(account => account.AccountId == cashAccount && account.FundId == fundId && account.Currency == book.Currency) != 1
            || balance.Accounts.Single(account => account.AccountId == cashAccount && account.FundId == fundId && account.Currency == book.Currency).Balance != broker.CashBalance)
            throw new InvalidDataException("BACKTEST.FINANCIAL.AUTHORITY_CASH_MISMATCH");
        if (standingGrant is {} grant)
        {
            var fund=book.Funds[0];
            if (grant.AuthorityEpoch <= 0 || book.AuthorityEpoch != grant.AuthorityEpoch || !fund.CanSpend ||
                now >= grant.ValidUntilUtc || fund.Reference.ValidUntilUtc < grant.ValidUntilUtc ||
                grant.DeploymentAuthorities is not { Length:4 } || fund.Deployments.Length != 4 ||
                fund.Deployments.Any(x => x.Reference.ValidUntilUtc < grant.ValidUntilUtc || !grant.DeploymentAuthorities.Contains(x.Reference)) ||
                fund.Reference.SourceWatermark != book.SourceWatermark || fund.Reference.ValuationWatermark != book.ValuationWatermark)
                throw new InvalidDataException("BACKTEST.FINANCIAL.STANDING_AUTHORITY_CHANGED");
            // A funded session grant pins these exact authority references. Reconfiguration is correctly forbidden while held.
            StandingGrantValidations++; completedFrame=frame; return;
        }
        if (pending is null)
        {
            var preparation = await financial.PrepareFinancialAuthorityAsync(scope, new(true), token).ConfigureAwait(false);
            Require(preparation, "source preparation");
            if (preparation.Value is not { Status: FinancialReadStatus.Found, Value.Draft: { } draft } prepared
                || prepared.ObservedAtUtc != now || prepared.FinancialRevision != observed.FinancialRevision
                || draft.Action != LedgerConfigurationAction.RefreshAuthority || draft.BookId != book.BookId || draft.Book is not { } next
                || next.BookId != book.BookId || next.ExecutionAccountReference != book.ExecutionAccountReference
                || next.Funds.Length != 1 || !next.Funds[0].CanSpend || next.Funds[0].Deployments.Length != baseline.Assignments.Length
                || next.Funds[0].Reference.ValidUntilUtc <= now || next.Funds[0].Reference.ValidUntilUtc > now.AddMinutes(5)
                || next.Funds[0].Deployments.Any(deployment => deployment.Reference.ValidUntilUtc <= now || deployment.Reference.ValidUntilUtc > now.AddMinutes(5)))
                throw new InvalidDataException("BACKTEST.FINANCIAL.AUTHORITY_SOURCE_NOT_QUALIFIED");
            var operation = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{Owner}/{clock.Identity.RunId:N}/{clock.Identity.Generation}/{date:yyyyMMdd}/{frame:N}/{prepared.FinancialRevision}")).AsSpan(0, 16));
            var command = new ConfigureLedgerCommand { CommandId = operation, OperationId = operation, PortfolioId = portfolioId,
                EntityId = new(portfolioId), PostEvents = true,
                Subject = new(ActorType.Command, ConfigureLedgerCommand.Actor, ConfigureLedgerCommand.Verb, portfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                CorrelationId = operation, CausationId = operation, RequestedAtUtc = now,
                ExpiresAtUtc = next.Funds[0].Deployments.Min(deployment => deployment.Reference.ValidUntilUtc),
                ExpectedFinancialRevision = prepared.FinancialRevision, Access = scope.Access!, Body = draft with { Reason = AuditReason } };
            pending = command with { InputSha256 = FinancialCanonicalHash.Request(command) };
            MessageOrigins.ForPublication(pending, clock);
        }
        var accepted = await financial.ConfigureAsync(pending, token).ConfigureAwait(false);
        Require(accepted, "authority commit");
        var receipt = await database.ReadOperationAsync<LedgerConfigurationCompletedEvent>(portfolioId, pending.OperationId, pending.InputSha256, token).ConfigureAwait(false)
            ?? throw new InvalidDataException("BACKTEST.FINANCIAL.AUTHORITY_COMMIT_NOT_OBSERVED");
        var committed = await database.ReadBookAsync(portfolioId, token).ConfigureAwait(false);
        if (committed is null || FinancialCanonicalHash.Compute(committed) != FinancialCanonicalHash.Compute(pending.Body.Book!)
            || receipt.Receipt.OperatingState != "Active")
            throw new InvalidDataException("BACKTEST.FINANCIAL.AUTHORITY_COMMITTED_SOURCE_MISMATCH");
        LastRenewal = new(date, pending.RequestedAtUtc, pending.OperationId, pending.ExpectedFinancialRevision,
            receipt.Receipt.FinancialRevision, committed.Funds[0].Reference.ValidUntilUtc, committed.SourceWatermark);
        Renewals++; completedFrame = frame; pending = null;
    }

    static void Require<T>(ServiceResult<T> result, string step)
    { if (!result.Success || result.Value is null) throw new InvalidDataException($"BACKTEST.FINANCIAL.AUTHORITY_REJECTED:{step}:{result.ErrorCode}:{result.ErrorMessage}"); }

    public async ValueTask DisposeAsync()
    {
        Task? running;
        lock (gate)
        {
            if (disposed) return;
            disposed = true; schedule?.Dispose(); schedule = null;
            lifetime.Cancel(); running = active;
        }
        if (running is not null)
            try { await running.ConfigureAwait(false); } catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        lifetime.Dispose();
    }
}
