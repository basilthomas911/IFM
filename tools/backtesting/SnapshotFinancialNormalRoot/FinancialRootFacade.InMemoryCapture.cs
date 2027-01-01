using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;

namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialInMemoryCaptureScope(Guid RunId,string Namespace,string EvaluationScopeId,string Contract,DateOnly Session);

public sealed partial class FinancialRootFacade
{
    EsDailyPublishedPortfolioRiskPolicy[]? preparedInMemoryPolicies;
    bool preparingInMemoryPolicies;
    DateTime? preparedInMemoryBindingEnd;
    public const string InMemorySourceClassification="SyntheticControlled.CSharpPreparedSource";
    public async Task DeclareInMemoryPreparedBindingEndAsync(long actualLastLoadedAvailableNs,CancellationToken token)
    {
        await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
        if(preparedInMemoryBindingEnd is not null||actualPreparedConfigurationDeployment is not null||preparedInMemoryPolicies is not null||
            WorkerBusinessAdmissionEstablished()||actualProtectionSource is null)
            throw new InvalidOperationException("FINANCIAL.MEMORY.DECLARE_FINITE_BINDING_BEFORE_PREPARATION");
        preparedInMemoryBindingEnd=FinancialPreparedBindingValidity.RequestEnd(actualLastLoadedAvailableNs,clock.GetUtcNow().UtcDateTime,actualProtectionSource.Activation.FlattenUtc);
    }
    public FinancialInMemoryCaptureScope ReadInMemoryCaptureScope()
    {
        if(preparedInMemoryPolicies?.Length!=4)throw new InvalidOperationException("FINANCIAL.MEMORY.PREPARED_INPUTS_REQUIRED");
        return new(invocation.Subject.RunId,actualSnapshotNamespace,invocation.Subject.RunId.ToString("D"),invocation.Subject.Contract,RequireActualConfigurationDeployment().Request.SessionId.Date);
    }

    /// <summary>Call once in the genuine prepared startup frame, before replay input load closes.
    /// Freezes published configuration only. Every later authority export still reads actual financial state.</summary>
    public async Task PrepareInMemoryFinancialInputsAsync(CancellationToken token)
    {
        if(preparedInMemoryPolicies is not null||preparingInMemoryPolicies)throw new InvalidOperationException("FINANCIAL.MEMORY.ONE_PREPARATION_REQUIRED");
        await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
        if(WorkerBusinessAdmissionEstablished())throw new InvalidOperationException("FINANCIAL.MEMORY.PREPARE_BEFORE_BUSINESS_ADMISSION");
        preparingInMemoryPolicies=true;
        try
        {
            await ExportActualFinancialAuthorityAsync(actualSnapshotNamespace,invocation.Subject.RunId.ToString("D"),RequireActualConfigurationDeployment().Request.SessionId.Date,clock.GetTimestamp(),token).ConfigureAwait(false);
            if(preparedInMemoryPolicies?.Length!=4)throw new InvalidOperationException("FINANCIAL.MEMORY.COMPLETE_REAL_POLICY_INPUTS_REQUIRED");
            if(preparedInMemoryBindingEnd is not{} end||preparedInMemoryPolicies.Any(p=>p.SizingAuthority.ValidUntilUtc<end)||paper?.ActiveGrant?.ValidUntilUtc<end)
                throw new InvalidOperationException("FINANCIAL.MEMORY.PUBLISHED_FINANCIAL_AUTHORITY_DOES_NOT_COVER_LOADED_WAVE");
        }
        finally{preparingInMemoryPolicies=false;}
    }
    bool WorkerBusinessAdmissionEstablished()=>TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerEpochProtocolScope.Current?.BusinessAdmissionEstablished==true;

    /// <summary>Pure normal capture over declared prepared C# source views. These are controlled source
    /// facts, never represented as native ITI completion. Current money authority is supplied by the real owner.</summary>
    public async Task<ImmutableArray<EsDailyStrategySnapshot>> CapturePreparedInMemorySnapshotGroupAsync(
        EsDailySnapshotCaptureTrigger trigger,EsDailySnapshotSourceView? sourceView,
        ImmutableArray<EsDailySnapshotAuxiliaryPublication> preparedAuxiliaries,string sourceClassification,CancellationToken token)
    {
        await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
        if(preparedInMemoryPolicies?.Length!=4||sourceClassification!=InMemorySourceClassification||trigger.Namespace!=actualSnapshotNamespace||
            trigger.EvaluationScopeId!=invocation.Subject.RunId.ToString("D")||trigger.KnowledgeCutNs!=clock.GetTimestamp()||preparedAuxiliaries.Length>64)
            throw new InvalidDataException("FINANCIAL.MEMORY.EXACT_PREPARED_CAPTURE_SCOPE_REQUIRED");
        var date=RequireActualConfigurationDeployment().Request.SessionId.Date;
        var financial=await ExportActualFinancialAuthorityAsync(trigger.Namespace,trigger.EvaluationScopeId,date,clock.GetTimestamp(),token).ConfigureAwait(false);
        var configurations=provider.GetRequiredService<EsDailySnapshotPreparationMemory>().ReadRetained(invocation.Subject.Contract,date,financial.LogicalUtcKnowledgeCutNs);
        var actual=financial.Publication??EsDailySnapshotFinancialProjection.Missing(new(trigger.Namespace,trigger.EvaluationScopeId,invocation.Subject.Contract,date),financial.LogicalUtcKnowledgeCutNs);
        return FinancialPreparedSnapshotCapture.Capture(trigger,sourceView,preparedAuxiliaries,configurations,
            actual,provider.GetRequiredService<EsDailyCanonicalLimits>());
    }
}
