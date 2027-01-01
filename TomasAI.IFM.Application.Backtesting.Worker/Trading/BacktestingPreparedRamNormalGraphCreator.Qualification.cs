using TomasAI.IFM.Application.Backtesting.Control;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>The two separately authorized durable-close qualification cuts. Neither is an ordinary Run release.</summary>
public enum BacktestingPreparedRamRecoverySetupCut
{
    AcceptedClosePendingFill = 1,
    CloseFilledAcknowledgementLost = 2
}

/// <summary>Backend-owned, one-use setup authorization for an exact isolated recovery case.
/// This is not a recovery receipt and cannot authorize the ordinary application creator.
/// No HTTP/UI/configuration binding creates this object.</summary>
public sealed class BacktestingPreparedRamRecoverySetupAuthorization
{
    readonly Guid runId, sourceEpoch, preparedSessionId;
    readonly string packageIdentity, preparedSha256;
    readonly DateTimeOffset expiresUtc;
    int claimed;

    public BacktestingPreparedRamRecoverySetupAuthorization(Guid runId, Guid sourceEpoch, Guid preparedSessionId,
        string packageIdentity, string preparedSha256, BacktestingPreparedRamRecoverySetupCut cut,
        DateTimeOffset expiresUtc)
    {
        if(runId==Guid.Empty||sourceEpoch==Guid.Empty||preparedSessionId==Guid.Empty||!Enum.IsDefined(cut)||
            packageIdentity is not{Length:64}||!packageIdentity.All(char.IsAsciiHexDigitLower)||
            preparedSha256 is not{Length:64}||!preparedSha256.All(char.IsAsciiHexDigitLower)||
            expiresUtc<=DateTimeOffset.UtcNow||expiresUtc>DateTimeOffset.UtcNow.AddMinutes(10))
            throw new ArgumentException("BACKTEST.FINANCIAL.EXACT_BOUNDED_RECOVERY_SETUP_AUTHORIZATION_REQUIRED");
        this.runId=runId;this.sourceEpoch=sourceEpoch;this.preparedSessionId=preparedSessionId;
        this.packageIdentity=packageIdentity;this.preparedSha256=preparedSha256;this.expiresUtc=expiresUtc;Cut=cut;
    }

    public BacktestingPreparedRamRecoverySetupCut Cut{get;}
    internal void Claim(BacktestingPreparedResidentContext prepared,BacktestingResidentRunContext run)
    {
        Require(prepared,run,CancellationToken.None);
        if(Interlocked.CompareExchange(ref claimed,1,0)!=0)
            throw new InvalidOperationException("BACKTEST.FINANCIAL.RECOVERY_SETUP_AUTHORIZATION_ALREADY_USED");
    }
    internal ValueTask Require(BacktestingPreparedResidentContext prepared,BacktestingResidentRunContext run,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(DateTimeOffset.UtcNow>=expiresUtc||run.RunId!=runId||run.SourceEpoch!=sourceEpoch||
            run.PreparedSessionId!=preparedSessionId||prepared.PreparedSessionId!=preparedSessionId||
            prepared.PayloadSha256!=preparedSha256||packageIdentity!=BacktestingPreparedFinancialAdmission.PackageIdentity())
            throw new InvalidOperationException("BACKTEST.FINANCIAL.RECOVERY_SETUP_AUTHORIZATION_MISMATCH");
        return ValueTask.CompletedTask;
    }
}

public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
    /// <summary>Explicit backend qualification-only setup using the same normal application graph.
    /// The caller owns the exact allocation and must establish and recover the declared durable-close cut.
    /// It must never issue an ordinary financial Run or publish a qualification receipt before actual recovery/readback.
    /// This entry is not registered in the resident factory, control endpoints or saved configuration.</summary>
    public ValueTask<BacktestingResidentFinancialGraph> CreateRecoveryQualificationSetupAsync(
        BacktestingPreparedResidentContext prepared,BacktestingResidentRunContext run,
        BacktestingResidentFinancialSetup setup,BacktestingPreparedRamRecoverySetupAuthorization authorization,
        CancellationToken admission)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        admission.ThrowIfCancellationRequested();
        if(!executionReleased)throw new BacktestingControlFailure(503,"BACKTEST.FINANCIAL.EXECUTION_NOT_RELEASED");
        input.Validate();authorization.Claim(prepared,run);
        return CreateCoreAsync(prepared,run,setup,ct=>authorization.Require(prepared,run,ct),admission);
    }
}
