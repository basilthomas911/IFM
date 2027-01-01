using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>One-use backend-only authorization for an explicitly isolated automatic-monitoring proof.
/// This is not a crash-recovery receipt, normal Run release or HTTP/saved-configuration capability.</summary>
public sealed class BacktestingPreparedRamMonitoringQualificationAuthorization
{
    readonly Guid runId, sourceEpoch, preparedSessionId;
    readonly string packageIdentity, preparedSha256;
    readonly DateTimeOffset expires;
    int claimed;

    public BacktestingPreparedRamMonitoringQualificationAuthorization(Guid runId, Guid sourceEpoch,
        Guid preparedSessionId, string packageIdentity, string preparedSha256, DateTimeOffset expires)
    {
        if(runId==Guid.Empty||sourceEpoch==Guid.Empty||preparedSessionId==Guid.Empty||
            packageIdentity is not{Length:64}||!packageIdentity.All(char.IsAsciiHexDigitLower)||
            preparedSha256 is not{Length:64}||!preparedSha256.All(char.IsAsciiHexDigitLower)||
            expires<=DateTimeOffset.UtcNow||expires>DateTimeOffset.UtcNow.AddMinutes(5))
            throw new ArgumentException("BACKTEST.MONITORING.EXACT_QUALIFICATION_AUTHORIZATION_REQUIRED");
        this.runId=runId;this.sourceEpoch=sourceEpoch;this.preparedSessionId=preparedSessionId;
        this.packageIdentity=packageIdentity;this.preparedSha256=preparedSha256;this.expires=expires;
    }
    internal void Claim(BacktestingPreparedResidentContext prepared,BacktestingResidentRunContext run)
    {
        Require(prepared,run,CancellationToken.None);
        if(Interlocked.CompareExchange(ref claimed,1,0)!=0)
            throw new InvalidOperationException("BACKTEST.MONITORING.QUALIFICATION_ALREADY_USED");
    }
    internal ValueTask Require(BacktestingPreparedResidentContext prepared,BacktestingResidentRunContext run,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(DateTimeOffset.UtcNow>=expires||run.RunId!=runId||run.SourceEpoch!=sourceEpoch||
            run.PreparedSessionId!=preparedSessionId||prepared.PreparedSessionId!=preparedSessionId||
            prepared.PayloadSha256!=preparedSha256||packageIdentity!=BacktestingPreparedFinancialAdmission.PackageIdentity()||
            prepared.Payload.Classification!=BacktestingPreparedSourceClassification.SyntheticControlled)
            throw new InvalidOperationException("BACKTEST.MONITORING.QUALIFICATION_BINDING_CHANGED");
        return ValueTask.CompletedTask;
    }
}

public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
    /// <summary>Explicit private qualification entry using the complete normal graph. Ordinary
    /// CreateAsync continues to require its current recovery receipt; no receipt is fabricated here.</summary>
    public async ValueTask<BacktestingPreparedRamQualificationGraph> CreateMonitoringQualificationGraphAsync(
        BacktestingPreparedResidentContext prepared,BacktestingResidentRunContext run,BacktestingResidentFinancialSetup setup,
        BacktestingPreparedRamMonitoringQualificationAuthorization authorization,CancellationToken admission)
    {
        ArgumentNullException.ThrowIfNull(authorization);admission.ThrowIfCancellationRequested();
        if(!executionReleased)throw new BacktestingControlFailure(503,"BACKTEST.FINANCIAL.EXECUTION_NOT_RELEASED");
        input.Validate();
        if(input.Deployment.Request.Portfolio.ContractCapitalPolicyVersion!=EsDailyCapitalPolicy.StoneXVersion||
            input.Deployment.Request.Portfolio.MaximumContracts!=15)
            throw new InvalidOperationException("BACKTEST.MONITORING.EXPLICIT_STONEX_CAP15_REQUIRED");
        authorization.Claim(prepared,run);
        var graph=await CreateCoreAsync(prepared,run,setup,ct=>authorization.Require(prepared,run,ct),admission).ConfigureAwait(false);
        return DescribeOwnedGraph(graph,run);
    }
}
