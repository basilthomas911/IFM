using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

public interface IParameterSetsApi
{
    /// <summary>Builds a detached concrete working copy encoded directly as MessagePack.</summary>
    Task<ServiceResult<ParameterSetValue>> PreviewValuesAsync(Guid setId, string componentCode,
        int targetHorizon = (int)TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily,
        ParameterSetValue? source = null, bool rebuildIntervals = false, CancellationToken token = default);
    /// <summary>Validates concrete parameter values without a serialized parameter document.</summary>
    Task<ServiceResult<ParameterValidationReport>> ValidateValuesAsync(ParameterSetValue parameters,
        string componentCode, int schemaVersion, CancellationToken token = default);

    Task<ServiceResult<ParameterLegacyVersion[]>> LegacyVersionsAsync(int offset = 0, CancellationToken token = default);
    Task<ServiceResult<CreateParameterSetCommand>> PreviewLegacyMigrationAsync(Guid setId, int version, CancellationToken token = default);
    Task<ServiceResult<ParameterSignalMonitoringSnapshot>> SignalMonitoringAsync(Guid runId, CancellationToken token = default);
    Task<ServiceResult<ParameterSignalStartupReport>> StartupReportAsync(Guid runId, CancellationToken token = default);
    Task<ServiceResult<GuidResult>> RecordStartupReportAsync(RecordSignalStartupReportCommand command, CancellationToken token = default);
    Task<ServiceResult<ParameterStartupRun>> StartupRunAsync(Guid runId, CancellationToken token = default);
    Task<ServiceResult<ParameterStartupRun[]>> StartupRunsAsync(CancellationToken token = default);
    Task<ServiceResult<GuidResult>> ApplyStartupAsync(ApplySignalStartupPlanCommand command, CancellationToken token = default);
    Task<ServiceResult<GuidResult>> ReleaseStartupAsync(ReleaseSignalStartupPlanCommand command, CancellationToken token = default);
    Task<ServiceResult<ParameterSignalStartupPlan>> PreviewStartupAsync(Guid runId, CancellationToken token = default);
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "Preserve the published overload parameter order used by existing callers.")]
    Task<ServiceResult<ParameterSchemaDefinition>> SchemaAsync(int schemaVersion, CancellationToken token = default, string componentCode = ParameterSchemaRegistry.RegimeComponent);
    Task<ServiceResult<ParameterComponentSummary[]>> ComponentsAsync(CancellationToken token = default);
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068", Justification = "Preserve the published overload parameter order used by existing callers.")]
    Task<ServiceResult<ParameterSetVersion[]>> VersionsAsync(Guid? setId = null, CancellationToken token = default, string componentCode = ParameterSchemaRegistry.RegimeComponent);
    Task<ServiceResult<GuidResult>> CreateAsync(CreateParameterSetCommand command, CancellationToken token = default);
    Task<ServiceResult<GuidResult>> SaveAsync(SaveParameterDraftCommand command, CancellationToken token = default);
    Task<ServiceResult<ParameterSetSnapshot>> StateAsync(Guid setId, CancellationToken token = default);
    /// <summary>Reads one exact version with its current committed lifecycle metadata; no history or cache.</summary>
    /// <summary>Reads the current assigned ES root and its ordered exact children without history or cache.</summary>
    Task<ServiceResult<AssignedEsDailyPublicationBundle>> AssignedEsDailyBundleAsync(ParameterAssignmentScope scope,CancellationToken token=default);
    Task<ServiceResult<ParameterSetVersion?>> VersionAsync(ParameterVersionRef reference, CancellationToken token = default);
    Task<ServiceResult<GuidResult>> RetireAsync(RetireParameterVersionCommand command, CancellationToken token = default);
    Task<ServiceResult<GuidResult>> RenameAsync(RenameParameterSetCommand command, CancellationToken token = default);
    Task<ServiceResult<GuidResult>> PublishAsync(PublishParameterVersionCommand command, CancellationToken token = default);
    Task<ServiceResult<ParameterAssignmentSnapshot>> AssignmentAsync(string workflowDefinitionId, int targetHorizon, CancellationToken token = default);
    /// <summary>Reads authoritative assignment state for an explicit typed consumer scope.</summary>
    Task<ServiceResult<ParameterAssignmentSnapshot>> AssignmentAsync(ParameterAssignmentScope scope, CancellationToken token = default);
    Task<ServiceResult<GuidResult>> AssignAsync(AssignParameterVersionCommand command, CancellationToken token = default);
    Task<ServiceResult<GuidResult>> DisableAssignmentAsync(DisableParameterAssignmentCommand command, CancellationToken token = default);
}
