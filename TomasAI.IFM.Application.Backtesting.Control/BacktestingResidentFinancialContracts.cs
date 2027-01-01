namespace TomasAI.IFM.Application.Backtesting.Control;

public sealed record BacktestingResidentAuditStatus(Guid RunId,Guid SourceEpoch,string Phase,
    int PendingGroups,long CommittedEvents,long FinalizedSnapshots,long Dropped,long Unconfirmed,string? Failure=null)
{
    public string AuditEncodingVersion {get;init;}="LegacyJson.v1";
    public long CommittedBatches{get;init;}public long EncodedBytes{get;init;}public double EncodeMilliseconds{get;init;}public double DatabaseMilliseconds{get;init;}public double ActiveWriteMilliseconds{get;init;}
}
/// <summary>Independent bounded recording/cleanup ownership. Never gates financial release.</summary>
public interface IBacktestingResidentAuditOwner
{
    BacktestingResidentAuditStatus AuditStatus{get;}
    Task AuditCompletion{get;}
}

/// <summary>Observed owner state, separate from the best-effort strategy outcome.</summary>
public sealed record BacktestingResidentFinancialStatus(Guid RunId, Guid SourceEpoch, string Phase,
    bool MaterialStarted, bool Flat, bool Drained, bool Joined, string? RetentionReason = null, string? EvidencePath = null)
{
    public bool ReleaseQualified => Flat && Drained && Joined && RetentionReason is null;
}

/// <summary>A prepared runner opts into a fresh owned financial scope. Creation after acquiring
/// resources must either return that scope or throw BacktestingResidentFinancialScopeCreationFailure
/// carrying it; cancellation must never discard an allocated owner.</summary>
public interface IBacktestingResidentFinancialRunner : IBacktestingResidentRunner
{
    ValueTask<IBacktestingResidentFinancialScope> CreateScopeAsync(BacktestingResidentRunContext run, CancellationToken admissionToken);
}

/// <summary>Run cancellation stops strategy admission. Completion independently observes and joins
/// the actual financial owner; successful return alone does not qualify release. Disposal is only
/// permitted after Flat, Drained and Joined are observed for this run and source epoch.</summary>
public interface IBacktestingResidentFinancialScope : IAsyncDisposable
{
    Guid RunId { get; }
    Guid SourceEpoch { get; }
    BacktestingResidentFinancialStatus FinancialStatus { get; }
    BacktestingResidentFinancialView? FinancialView => null;
    Task<BacktestingResidentRunResult> RunAsync(CancellationToken admissionToken);
    Task CompleteAsync(CancellationToken materialToken);
}

public sealed class BacktestingResidentFinancialScopeCreationFailure(string code, IBacktestingResidentFinancialScope scope, Exception? innerException = null)
    : Exception(code, innerException)
{
    public IBacktestingResidentFinancialScope Scope { get; } = scope ?? throw new ArgumentNullException(nameof(scope));
}
