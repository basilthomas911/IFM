using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Application.Api.Nats.Client;

public sealed class ParameterSetsApi(IActorProducer producer) : NatsClientApi(producer), IParameterSetsApi
{
    public Task<ServiceResult<ParameterSetValue>> PreviewValuesAsync(Guid setId, string componentCode,
        int targetHorizon = (int)TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily,
        ParameterSetValue? source = null, bool rebuildIntervals = false, CancellationToken token = default)
    {
        var query = new PreviewTypedParameterDraftQuery { SetId=setId,ComponentCode=componentCode,TargetHorizon=targetHorizon,
            Source=source is null ? null : ParameterValueCodec.Snapshot(source),RebuildIntervals=rebuildIntervals,
            Subject=QuerySubject(PreviewTypedParameterDraftQuery.Verb) };
        return RequestAsync<PreviewTypedParameterDraftQuery,ParameterSetValue>(query.Subject,query,token).AsTask();
    }
    public Task<ServiceResult<ParameterValidationReport>> ValidateValuesAsync(ParameterSetValue parameters,
        string componentCode, int schemaVersion, CancellationToken token = default)
    {
        var query = new ValidateTypedParameterCandidateQuery { Parameters=ParameterValueCodec.Snapshot(parameters),ComponentCode=componentCode,
            SchemaVersion=schemaVersion,Subject=QuerySubject(ValidateTypedParameterCandidateQuery.Verb) };
        return RequestAsync<ValidateTypedParameterCandidateQuery,ParameterValidationReport>(query.Subject,query,token).AsTask();
    }

    public Task<ServiceResult<ParameterSignalStartupPlan>> PreviewStartupAsync(Guid runId, CancellationToken token = default) { var q = new PreviewSignalStartupPlanQuery { StartupRunId = runId, Subject = QuerySubject(PreviewSignalStartupPlanQuery.Verb) }; return RequestAsync<PreviewSignalStartupPlanQuery, ParameterSignalStartupPlan>(q.Subject, q, token).AsTask(); }
    public Task<ServiceResult<ParameterStartupRun>> StartupRunAsync(Guid runId, CancellationToken token = default)
    {
        var q = new GetParameterStartupRunQuery { RunId = runId, Subject = QuerySubject(GetParameterStartupRunQuery.Verb) };
        return RequestAsync<GetParameterStartupRunQuery, ParameterStartupRun>(q.Subject, q, token).AsTask();
    }
    public async Task<ServiceResult<ParameterStartupRun[]>> StartupRunsAsync(CancellationToken token = default)
    {
        var q = new GetParameterStartupRunsQuery { Limit = 20, Subject = QuerySubject(GetParameterStartupRunsQuery.Verb) };
        var runs = new List<ParameterStartupRun>();
        for (var page = 0; page < 100; page++)
        {
            var result = await (RequestAsync<GetParameterStartupRunsQuery, ParameterStartupRun[]>(q.Subject, q, token)).ConfigureAwait(false);
            if (!result.Success || result.Value is null) return result;
            runs.AddRange(result.Value);
            if (result.Value.Length < q.Limit) return new ServiceOk<ParameterStartupRun[]>(runs.ToArray());
            var last = result.Value[^1];
            q = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(q, q with { AfterCreatedAtUtc = last.CreatedAtUtc, AfterRunId = last.RunId });
        }
        return new ServiceFailed<ParameterStartupRun[]>(33101, "Parameter startup history exceeds 2000 runs.");
    }
    public Task<ServiceResult<GuidResult>> ApplyStartupAsync(ApplySignalStartupPlanCommand command, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(command); var c = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(command, command with { EntityId = new ParameterStartupEntityId(command.RunId), Subject = new ActorSubject(ActorType.Command, ApplySignalStartupPlanCommand.Actor, ApplySignalStartupPlanCommand.Verb, command.RunId.ToString("N")) }); return SendPreparedAsync(new(Startup: c), token); }
    public Task<ServiceResult<GuidResult>> ReleaseStartupAsync(ReleaseSignalStartupPlanCommand command, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(command); var c = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(command, command with { EntityId = new ParameterStartupEntityId(command.RunId), Subject = new ActorSubject(ActorType.Command, ReleaseSignalStartupPlanCommand.Actor, ReleaseSignalStartupPlanCommand.Verb, command.RunId.ToString("N")) }); return RequestCommandResultAsync<ReleaseSignalStartupPlanCommand, ParameterStartupEntityId, GuidResult>(c, c.EntityId, token).AsTask(); }
    public Task<ServiceResult<GuidResult>> RecordStartupReportAsync(RecordSignalStartupReportCommand command, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(command); var c = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(command, command with { EntityId = new ParameterStartupEntityId(command.RunId), Subject = new ActorSubject(ActorType.Command, RecordSignalStartupReportCommand.Actor, RecordSignalStartupReportCommand.Verb, command.RunId.ToString("N")) }); return RequestCommandResultAsync<RecordSignalStartupReportCommand, ParameterStartupEntityId, GuidResult>(c, c.EntityId, token).AsTask(); }
    public Task<ServiceResult<ParameterSignalStartupReport>> StartupReportAsync(Guid runId, CancellationToken token = default) { var q = new GetParameterStartupReportQuery { RunId = runId, Subject = QuerySubject(GetParameterStartupReportQuery.Verb) }; return RequestAsync<GetParameterStartupReportQuery, ParameterSignalStartupReport>(q.Subject, q, token).AsTask(); }
    public Task<ServiceResult<ParameterSignalMonitoringSnapshot>> SignalMonitoringAsync(Guid runId, CancellationToken token = default) { var q = new GetParameterSignalMonitoringQuery { RunId = runId, Subject = QuerySubject(GetParameterSignalMonitoringQuery.Verb) }; return RequestAsync<GetParameterSignalMonitoringQuery, ParameterSignalMonitoringSnapshot>(q.Subject, q, token).AsTask(); }
    public Task<ServiceResult<ParameterLegacyVersion[]>> LegacyVersionsAsync(int offset = 0, CancellationToken token = default) { var q = new ListLegacyParameterVersionsQuery { Offset = offset, Subject = QuerySubject(ListLegacyParameterVersionsQuery.Verb) }; return RequestAsync<ListLegacyParameterVersionsQuery, ParameterLegacyVersion[]>(q.Subject, q, token).AsTask(); }
    public Task<ServiceResult<CreateParameterSetCommand>> PreviewLegacyMigrationAsync(Guid setId, int version, CancellationToken token = default) { var q = new PreviewLegacyParameterMigrationQuery { SetId = setId, Version = version, Subject = QuerySubject(PreviewLegacyParameterMigrationQuery.Verb) }; return RequestAsync<PreviewLegacyParameterMigrationQuery, CreateParameterSetCommand>(q.Subject, q, token).AsTask(); }
    static ActorSubject QuerySubject(string verb) => new(ActorType.Query, verb switch
    {
        GetParameterAssignmentQuery.Verb => "ParameterAssignmentQuery",
        PreviewSignalStartupPlanQuery.Verb or GetParameterStartupRunQuery.Verb or GetParameterStartupRunsQuery.Verb
            or GetParameterStartupReportQuery.Verb or GetParameterSignalMonitoringQuery.Verb => "ParameterStartupQuery",
        _ => "ParameterSetQuery"
    }, verb, ActorEntityId.Default.Format());
    public Task<ServiceResult<ParameterComponentSummary[]>> ComponentsAsync(CancellationToken token = default) { var q = new ListParameterComponentsQuery { Subject = QuerySubject(ListParameterComponentsQuery.Verb) }; return RequestAsync<ListParameterComponentsQuery, ParameterComponentSummary[]>(q.Subject, q, token).AsTask(); }
    public async Task<ServiceResult<ParameterSetVersion[]>> VersionsAsync(Guid? setId = null, CancellationToken token = default, string componentCode = ParameterSchemaRegistry.RegimeComponent)
    {
        var q = new ListParameterVersionsQuery { ComponentCode = componentCode, SetId = setId ?? Guid.Empty, Subject = QuerySubject(ListParameterVersionsQuery.Verb) };
        var versions = new List<ParameterSetVersion>();
        for (var page = 0; page < 100; page++)
        {
            var result = await (RequestAsync<ListParameterVersionsQuery, ParameterSetVersion[]>(q.Subject, q, token)).ConfigureAwait(false);
            if (!result.Success || result.Value is null) return result;
            versions.AddRange(result.Value);
            if (result.Value.Length < q.Limit) return new ServiceOk<ParameterSetVersion[]>(versions.ToArray());
            var last = result.Value[^1]; q = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(q, q with { AfterName = last.Name, AfterSetId = last.Reference.SetId, AfterVersion = last.Reference.Version });
        }
        return new ServiceFailed<ParameterSetVersion[]>(33101, "Parameter listing exceeds 10000 versions. Select a specific set.");
    }

    public Task<ServiceResult<ParameterSchemaDefinition>> SchemaAsync(int schemaVersion, CancellationToken token = default, string componentCode = ParameterSchemaRegistry.RegimeComponent) { var q = new GetParameterSchemaQuery { ComponentCode = componentCode, SchemaVersion = schemaVersion, Subject = QuerySubject(GetParameterSchemaQuery.Verb) }; return RequestAsync<GetParameterSchemaQuery, ParameterSchemaDefinition>(q.Subject, q, token).AsTask(); }
    public Task<ServiceResult<GuidResult>> CreateAsync(CreateParameterSetCommand command, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var c = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(command, command with { Subject = new ActorSubject(ActorType.Command, CreateParameterSetCommand.Actor, CreateParameterSetCommand.Verb, command.EntityId.Format()) });
        if (c.LegacySource is not null) return SendPreparedAsync(new(Creation: c), token);
        return RequestCommandResultAsync<CreateParameterSetCommand, ParameterSetEntityId, GuidResult>(c, c.EntityId, token).AsTask();
    }
    public Task<ServiceResult<GuidResult>> SaveAsync(SaveParameterDraftCommand command, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var c = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(command, command with { Subject = new ActorSubject(ActorType.Command, SaveParameterDraftCommand.Actor, SaveParameterDraftCommand.Verb, command.EntityId.Format()) });
        return RequestCommandResultAsync<SaveParameterDraftCommand, ParameterSetEntityId, GuidResult>(c, c.EntityId, token).AsTask();
    }
    public Task<ServiceResult<GuidResult>> PublishAsync(PublishParameterVersionCommand command, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var c = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(command, command with { Subject = new ActorSubject(ActorType.Command, PublishParameterVersionCommand.Actor, PublishParameterVersionCommand.Verb, command.EntityId.Format()) });
        return SendPreparedAsync(new(Publication: c), token);
    }
    public Task<ServiceResult<AssignedEsDailyPublicationBundle>> AssignedEsDailyBundleAsync(ParameterAssignmentScope scope,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var query=new GetAssignedEsDailyPublicationBundleQuery{Scope=scope,Subject=QuerySubject(GetAssignedEsDailyPublicationBundleQuery.Verb)};
        return RequestAsync<GetAssignedEsDailyPublicationBundleQuery,AssignedEsDailyPublicationBundle>(query.Subject,query,token).AsTask();
    }
    public Task<ServiceResult<ParameterSetVersion?>> VersionAsync(ParameterVersionRef reference, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var query = new GetParameterSetVersionQuery { Reference = reference, Subject = QuerySubject(GetParameterSetVersionQuery.Verb) };
        return RequestAsync<GetParameterSetVersionQuery, ParameterSetVersion?>(query.Subject, query, token).AsTask();
    }
    public Task<ServiceResult<ParameterSetSnapshot>> StateAsync(Guid setId, CancellationToken token = default)
    { var q = new GetParameterSetStateQuery { SetId = setId, Subject = QuerySubject(GetParameterSetStateQuery.Verb) }; return RequestAsync<GetParameterSetStateQuery, ParameterSetSnapshot>(q.Subject, q, token).AsTask(); }
    public Task<ServiceResult<GuidResult>> RenameAsync(RenameParameterSetCommand command, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var c = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(command, command with { Subject = new ActorSubject(ActorType.Command, RenameParameterSetCommand.Actor, RenameParameterSetCommand.Verb, command.EntityId.Format()) });
        return RequestCommandResultAsync<RenameParameterSetCommand, ParameterSetEntityId, GuidResult>(c, c.EntityId, token).AsTask();
    }
    public Task<ServiceResult<ParameterAssignmentSnapshot>> AssignmentAsync(string workflowDefinitionId, int targetHorizon, CancellationToken token = default)
    { var q = new GetParameterAssignmentQuery { WorkflowDefinitionId = workflowDefinitionId, TargetHorizon = targetHorizon, Subject = QuerySubject(GetParameterAssignmentQuery.Verb) }; return RequestAsync<GetParameterAssignmentQuery, ParameterAssignmentSnapshot>(q.Subject, q, token).AsTask(); }
    public Task<ServiceResult<ParameterAssignmentSnapshot>> AssignmentAsync(ParameterAssignmentScope scope, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var q = new GetParameterAssignmentQuery { Scope = scope, Subject = QuerySubject(GetParameterAssignmentQuery.Verb) };
        return RequestAsync<GetParameterAssignmentQuery, ParameterAssignmentSnapshot>(q.Subject, q, token).AsTask();
    }
    public Task<ServiceResult<GuidResult>> AssignAsync(AssignParameterVersionCommand command, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(command); var c = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(command, command with { Subject = new ActorSubject(ActorType.Command, AssignParameterVersionCommand.Actor, AssignParameterVersionCommand.Verb, command.EntityId.Format()) }); return SendPreparedAsync(new(Assignment: c), token); }
    public Task<ServiceResult<GuidResult>> DisableAssignmentAsync(DisableParameterAssignmentCommand command, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(command); var c = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(command, command with { Subject = new ActorSubject(ActorType.Command, DisableParameterAssignmentCommand.Actor, DisableParameterAssignmentCommand.Verb, command.EntityId.Format()) }); return RequestCommandResultAsync<DisableParameterAssignmentCommand, ParameterAssignmentEntityId, GuidResult>(c, c.EntityId, token).AsTask(); }
    public Task<ServiceResult<GuidResult>> RetireAsync(RetireParameterVersionCommand command, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(command); var c = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(command, command with { Subject = new ActorSubject(ActorType.Command, RetireParameterVersionCommand.Actor, RetireParameterVersionCommand.Verb, command.EntityId.Format()) }); return SendPreparedAsync(new(Retirement: c), token); }
    /// <summary>Prepares serialized owner evidence and retries only explicit pre-commit freshness rejections.</summary>
    async Task<ServiceResult<GuidResult>> SendPreparedAsync(ParameterCommandPreparation request, CancellationToken token)
    {
        ServiceResult<GuidResult>? last = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var query = new GetParameterCommandEvidenceQuery
            {
                Preparation = request,
                Subject = new(ActorType.Query, GetParameterCommandEvidenceQuery.Actor, GetParameterCommandEvidenceQuery.Verb, ActorEntityId.Default.Format())
            };
            var prepared = await RequestAsync<GetParameterCommandEvidenceQuery, ParameterCommandEvidenceReadModel>(query.Subject, query, token).ConfigureAwait(false);
            if (!prepared.Success || prepared.Value is null)
            {
                last = new ServiceFailed<GuidResult>(prepared.ErrorCode, prepared.ErrorMessage);
                if (attempt == 2 || !IsPreparationRetryable(prepared.ErrorMessage))
                    return last;
                await Task.Delay(TimeSpan.FromMilliseconds(100 * (attempt + 1)), token).ConfigureAwait(false);
                continue;
            }
            if (prepared.Value.OperationId != request.OperationId)
                return new ServiceFailed<GuidResult>(33101, "PARAM.PREPARATION_IDENTITY_MISMATCH");
            last = request.WithEvidence(prepared.Value) switch
            {
                { Assignment: { } command } => await RequestCommandResultAsync<AssignParameterVersionCommand, ParameterAssignmentEntityId, GuidResult>(command, command.EntityId, token).ConfigureAwait(false),
                { Retirement: { } command } => await RequestCommandResultAsync<RetireParameterVersionCommand, ParameterSetEntityId, GuidResult>(command, command.EntityId, token).ConfigureAwait(false),
                { Publication: { } command } => await RequestCommandResultAsync<PublishParameterVersionCommand, ParameterSetEntityId, GuidResult>(command, command.EntityId, token).ConfigureAwait(false),
                { Creation: { } command } => await RequestCommandResultAsync<CreateParameterSetCommand, ParameterSetEntityId, GuidResult>(command, command.EntityId, token).ConfigureAwait(false),
                { Startup: { } command } => await RequestCommandResultAsync<ApplySignalStartupPlanCommand, ParameterStartupEntityId, GuidResult>(command, command.EntityId, token).ConfigureAwait(false),
                _ => new ServiceFailed<GuidResult>(33010, "PARAM.PREPARATION_INVALID")
            };
            if (last.Success || !last.ErrorMessage.Contains("PARAM.EVIDENCE_STALE", StringComparison.Ordinal)) return last;
        }
        return last!;
    }

    static bool IsPreparationRetryable(string message) =>
        message.Contains("PARAM.EVIDENCE_STALE", StringComparison.Ordinal) ||
        message.Contains("PARAM.PROJECTION_LAG", StringComparison.Ordinal);

}
