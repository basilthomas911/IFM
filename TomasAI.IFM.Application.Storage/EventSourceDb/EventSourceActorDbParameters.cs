using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using static TomasAI.IFM.Shared.Storage.BindValues;

namespace TomasAI.IFM.Application.Storage.EventSourceDb;

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct ClaimEventProjectorOutbox(
    string projectorName,
    Guid dispatchToken,
    DateTime dispatchLeaseExpiresAtUtc,
    DateTime nowUtc,
    int batchSize) : IBindValue
{
    public object Bind() => Values(
        Text(projectorName),
        Uuid(dispatchToken),
        TimestampTz(dispatchLeaseExpiresAtUtc),
        TimestampTz(nowUtc),
        Integer(batchSize));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct DeleteEventLog(long eventVersion) : IBindValue
{
    public object Bind() => Values(Bigint(eventVersion));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct DeleteEventLogByStreamId(long streamId) : IBindValue
{
    public object Bind() => Values(Bigint(streamId));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct DeleteEventNameId(string eventName, string eventTypeName) : IBindValue
{
    public object Bind() => Values(Text(eventName), Text(eventTypeName));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct DeleteEventStreamById(long eventStreamId) : IBindValue
{
    public object Bind() => Values(Bigint(eventStreamId));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct DeleteEventStreamId(string eventStream) : IBindValue
{
    public object Bind() => Values(Text(eventStream));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetCommandLog(Guid commandId) : IBindValue
{
    public object Bind() => Values(Uuid(commandId));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventLogByEventStreamId(long eventStreamId) : IBindValue
{
    public object Bind() => Values(Bigint(eventStreamId));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventLogByEventVersion(long eventVersion) : IBindValue
{
    public object Bind() => Values(Bigint(eventVersion));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventLogByMaxEventVersion(long eventStreamId, long maxEventVersion) : IBindValue
{
    public object Bind() => Values(Bigint(eventStreamId), Bigint(maxEventVersion));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventLogFromSnapshotLastNRange(
    long eventStreamId,
    int[] snapshotEventNameId,
    int[] rangeEventNameId,
    int lastNRange) : IBindValue
{
    public object Bind() => Values(
        Bigint(eventStreamId),
        snapshotEventNameId,
        rangeEventNameId,
        Integer(lastNRange));
    public GetEventLogFromSnapshotLastNRange(long stream, int snapshot, int range, int count) : this(stream, [snapshot], [range], count) { }
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventLogLastNRange(long eventStreamId) : IBindValue
{
    public object Bind() => Values(Bigint(eventStreamId));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventLogLastNRangeByEventName(
    long eventStreamId,
    int[] eventNameId,
    int lastNRange) : IBindValue
{
    public object Bind() => Values(
        Bigint(eventStreamId),
        eventNameId,
        Integer(lastNRange));
    public GetEventLogLastNRangeByEventName(long stream, int name, int count) : this(stream, [name], count) { }
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventNameId(string eventName, string eventTypeName) : IBindValue
{
    public object Bind() => Values(Text(eventName), Text(eventTypeName));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventProjectorOperationalSnapshot(
    string projectorName,
    DateTime nowUtc) : IBindValue
{
    public object Bind() => Values(Text(projectorName), TimestampTz(nowUtc));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventProjectorOperationalStatePage(
    string projectorName,
    string status,
    long afterEventId,
    int batchSize) : IBindValue
{
    public object Bind() => Values(
        Text(projectorName),
        Text(status),
        Bigint(afterEventId),
        Integer(batchSize));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventProjectorRecoveryPage(
    string projectorName,
    string eventNames,
    long afterEventId,
    DateTime nowUtc,
    int batchSize) : IBindValue
{
    public object Bind() => Values(
        Text(projectorName),
        Text(eventNames),
        Bigint(afterEventId),
        TimestampTz(nowUtc),
        Integer(batchSize));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventProjectorState(long eventId, string projectorName) : IBindValue
{
    public object Bind() => Values(Bigint(eventId), Text(projectorName));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventProjectorStreamCheckpoint(string projectorName, long eventStreamId) : IBindValue
{
    public object Bind() => Values(Text(projectorName), Bigint(eventStreamId));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetEventStreamId(string eventStream) : IBindValue
{
    public object Bind() => Values(Text(eventStream));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetMaxEventVersion(long eventStreamId, int[] snapshotEventNameId) : IBindValue
{
    public object Bind() => Values(Bigint(eventStreamId), snapshotEventNameId);
    public GetMaxEventVersion(long stream, int snapshot) : this(stream, [snapshot]) { }
}

internal readonly record struct GetCompatibleEventNameIds(string name, string[] identities) : IBindValue
{
    public object Bind() => Values(Text(name), identities);
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetUncompletedEventProjectorEvents(string projectorName, string eventNames) : IBindValue
{
    public object Bind() => Values(Text(projectorName), Text(eventNames));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct InsertActorCommandLog(Guid commandId, string streamId, string aggregateName, string commandName, string commandTimestamp, string commandStatus, string commandData) : IBindValue
{
    public object Bind() => Values(Uuid(commandId), Text(streamId), Text(aggregateName), Text(commandName), Text(commandTimestamp), Text(commandStatus), Text(commandData));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct InsertEventLog(long eventStreamId, int eventNameId, byte[] eventData, Guid commandId, string eventTimestamp, string? messageOriginJson) : IBindValue
{
    public object Bind() => Values(Bigint(eventStreamId), Integer(eventNameId), Bytea(eventData), Uuid(commandId), Text(eventTimestamp), Text(messageOriginJson));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct InsertEventLogExpectedVersion(
    long eventStreamId,
    int eventNameId,
    byte[] eventData,
    Guid commandId,
    string eventTimestamp,
    long expectedStreamVersion,
    string? messageOriginJson) : IBindValue
{
    public object Bind() => Values(Bigint(eventStreamId), Integer(eventNameId), Bytea(eventData), Uuid(commandId),
        Text(eventTimestamp), Bigint(expectedStreamVersion), Text(messageOriginJson));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct InsertEventNameId(string eventName, string eventTypeName) : IBindValue
{
    public object Bind() => Values(Text(eventName), Text(eventTypeName));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct InsertEventStreamId(string eventStream) : IBindValue
{
    public object Bind() => Values(Text(eventStream));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct MarkEventProjectorOutboxPublished(
    string projectorName,
    long eventId,
    string effectKind,
    Guid dispatchToken,
    DateTime nowUtc,
    DateTime publishedAtUtc) : IBindValue
{
    public object Bind() => Values(
        Text(projectorName),
        Bigint(eventId),
        Text(effectKind),
        Uuid(dispatchToken),
        TimestampTz(nowUtc),
        TimestampTz(publishedAtUtc));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct ReleaseEventProjectorOutbox(
    string projectorName,
    long eventId,
    string effectKind,
    Guid dispatchToken,
    DateTime nowUtc,
    string status,
    DateTime? nextAttemptAtUtc,
    string lastError) : IBindValue
{
    public object Bind() => Values(
        Text(projectorName),
        Bigint(eventId),
        Text(effectKind),
        Uuid(dispatchToken),
        TimestampTz(nowUtc),
        Text(status),
        TimestampTz(nextAttemptAtUtc),
        Text(lastError));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct RetryEventProjectorExecution(
    long eventId,
    string projectorName,
    DateTime nowUtc,
    string updatedTimestamp) : IBindValue
{
    public object Bind() => Values(
        Bigint(eventId),
        Text(projectorName),
        TimestampTz(nowUtc),
        Text(updatedTimestamp));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct SkipEventProjectorExecution(
    long eventId,
    string projectorName,
    string reason,
    DateTime nowUtc,
    string updatedTimestamp) : IBindValue
{
    public object Bind() => Values(
        Bigint(eventId),
        Text(projectorName),
        Text(reason),
        TimestampTz(nowUtc),
        Text(updatedTimestamp));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct TryClaimEventProjectorExecution(
    long eventId,
    string projectorName,
    Guid executionToken,
    DateTime leaseExpiresAtUtc,
    DateTime nowUtc,
    string updatedTimestamp) : IBindValue
{
    public object Bind() => Values(
        Bigint(eventId),
        Text(projectorName),
        Uuid(executionToken),
        TimestampTz(leaseExpiresAtUtc),
        TimestampTz(nowUtc),
        Text(updatedTimestamp));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct TryCreateEventProjectorExecutionState(
    long eventId,
    string actorName,
    string projectorName,
    bool isReplay,
    int attemptNumber,
    string outcome,
    string stage,
    string errorMessage,
    string createdTimestamp,
    string updatedTimestamp,
    DateTime updatedAtUtc) : IBindValue
{
    public object Bind() => Values(
        Bigint(eventId),
        Text(actorName),
        Text(projectorName),
        Boolean(isReplay),
        Integer(attemptNumber),
        Text(outcome),
        Text(stage),
        Text(errorMessage),
        Text(createdTimestamp),
        Text(updatedTimestamp),
        TimestampTz(updatedAtUtc));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct TryReleaseEventProjectorExecution(
    long eventId,
    string projectorName,
    Guid executionToken,
    long expectedRevision,
    string expectedStage,
    DateTime nowUtc,
    int retryCount,
    DateTime nextAttemptAtUtc,
    DateTime lastErrorAtUtc,
    string errorMessage,
    DateTime updatedAtUtc,
    string updatedTimestamp) : IBindValue
{
    public object Bind() => Values(
        Bigint(eventId),
        Text(projectorName),
        Uuid(executionToken),
        Bigint(expectedRevision),
        Text(expectedStage),
        TimestampTz(nowUtc),
        Integer(retryCount),
        TimestampTz(nextAttemptAtUtc),
        TimestampTz(lastErrorAtUtc),
        Text(errorMessage),
        TimestampTz(updatedAtUtc),
        Text(updatedTimestamp));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct TryRenewEventProjectorExecution(
    long eventId,
    string projectorName,
    Guid executionToken,
    long expectedRevision,
    DateTime nowUtc,
    DateTime leaseExpiresAtUtc,
    string updatedTimestamp) : IBindValue
{
    public object Bind() => Values(
        Bigint(eventId),
        Text(projectorName),
        Uuid(executionToken),
        Bigint(expectedRevision),
        TimestampTz(nowUtc),
        TimestampTz(leaseExpiresAtUtc),
        Text(updatedTimestamp));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct TryTerminalizeEventProjectorExecution(
    long eventId,
    string projectorName,
    Guid executionToken,
    long expectedRevision,
    string expectedStage,
    DateTime nowUtc,
    string outcome,
    string lastCompletedStage,
    int retryCount,
    DateTime? lastErrorAtUtc,
    string errorMessage,
    string blockedReason,
    DateTime updatedAtUtc,
    string updatedTimestamp) : IBindValue
{
    public object Bind() => Values(
        Bigint(eventId),
        Text(projectorName),
        Uuid(executionToken),
        Bigint(expectedRevision),
        Text(expectedStage),
        TimestampTz(nowUtc),
        Text(outcome),
        Text(lastCompletedStage),
        Integer(retryCount),
        TimestampTz(lastErrorAtUtc),
        Text(errorMessage),
        Text(blockedReason),
        TimestampTz(updatedAtUtc),
        Text(updatedTimestamp));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct TryTerminalizeEventProjectorExecutionWithOutbox(
    TryTerminalizeEventProjectorExecution Transition,
    string effectKind,
    string messageId,
    string eventTypeName,
    byte[] eventPayload,
    DateTime createdAtUtc,
    string? messageOriginJson = null) : IBindValue
{
    public object Bind()
    {
        var values = (object?[])Transition.Bind();
        return Values(
            [.. values,
             Text(effectKind),
             Text(messageId),
             Text(eventTypeName),
             Bytea(eventPayload),
             TimestampTz(createdAtUtc),
             Text(messageOriginJson)]);
    }
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct TryTransitionEventProjectorExecution(
    long eventId,
    string projectorName,
    Guid executionToken,
    long expectedRevision,
    string expectedStage,
    DateTime nowUtc,
    string nextStage,
    string outcome,
    string lastCompletedStage,
    int retryCount,
    DateTime? nextAttemptAtUtc,
    DateTime? lastErrorAtUtc,
    string errorMessage,
    string blockedReason,
    DateTime updatedAtUtc,
    string updatedTimestamp) : IBindValue
{
    public object Bind() => Values(
        Bigint(eventId),
        Text(projectorName),
        Uuid(executionToken),
        Bigint(expectedRevision),
        Text(expectedStage),
        TimestampTz(nowUtc),
        Text(nextStage),
        Text(outcome),
        Text(lastCompletedStage),
        Integer(retryCount),
        TimestampTz(nextAttemptAtUtc),
        TimestampTz(lastErrorAtUtc),
        Text(errorMessage),
        Text(blockedReason),
        TimestampTz(updatedAtUtc),
        Text(updatedTimestamp));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct TryTransitionEventProjectorExecutionWithOutbox(
    TryTransitionEventProjectorExecution Transition,
    string effectKind,
    string messageId,
    string eventTypeName,
    byte[] eventPayload,
    DateTime createdAtUtc,
    string? messageOriginJson = null) : IBindValue
{
    public object Bind()
    {
        var values = (object?[])Transition.Bind();
        return Values(
            [.. values,
             Text(effectKind),
             Text(messageId),
             Text(eventTypeName),
             Bytea(eventPayload),
             TimestampTz(createdAtUtc),
             Text(messageOriginJson)]);
    }
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct UpdateCommandLog(Guid commandId, string commandStatus, DateTime updateTimestamp) : IBindValue
{
    public object Bind() => Values(Uuid(commandId), Text(commandStatus), Timestamp(updateTimestamp));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct UpsertEventProjectorState(
    long eventId,
    string actorName,
    string projectorName,
    bool isReplay,
    int attemptNumber,
    string outcome,
    string stage,
    string errorMessage,
    string createdTimestamp,
    string updatedTimestamp) : IBindValue
{
    public object Bind() => Values(
        Bigint(eventId),
        Text(actorName),
        Text(projectorName),
        Boolean(isReplay),
        Integer(attemptNumber),
        Text(outcome),
        Text(stage),
        Text(errorMessage),
        Text(createdTimestamp),
        Text(updatedTimestamp));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct GetCheckpointEventLogByIdentity(long stream, string[] identities) : IBindValue
{
    public object Bind() => Values(Bigint(stream), identities);
}

internal readonly record struct GetEventLogFromCreationWithNamedCheckpoint(string stream, string name, string[] identities) : IBindValue
{
    public object Bind() => Values(Text(stream), Text(name), identities);
}

internal readonly record struct AggregateWindowParameters(
        string Stream, string Sidecar, long Through, long MaximumCheckpointRevision, long ReplayAfter) : IBindValue
    {
        public object Bind() => BindValues.Values(Stream, Sidecar, Through, MaximumCheckpointRevision, ReplayAfter);
    }

internal readonly record struct AggregateFindParameters(string Stream, Guid? CommandId) : IBindValue
    {
        public object Bind() => CommandId is { } id ? BindValues.Values(Stream, id) : BindValues.Values(Stream);
    }
internal readonly record struct ConcernWindowParameters(string Concern, string Legacy, string[] Identities, bool UseCheckpoint) : IBindValue
    {
        public object Bind() => BindValues.Values(Concern, Legacy, Identities, UseCheckpoint);
    }
internal readonly record struct MaintenanceSourceStreams(string[] ExactStreams, string[] Prefixes) : IBindValue
{
    public object Bind() => Values(TextArray(ExactStreams), TextArray(Prefixes));
}

internal readonly record struct MaintenanceSourceStream(string Stream) : IBindValue
{
    public object Bind() => Values(Text(Stream));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct InvalidateFuturesItiSeals(string[] Streams, Guid[] Epochs) : IBindValue
{
    internal object?[] Values => [Streams, Epochs];
    public object Bind() => Values;
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct ReadOriginalFuturesItiJournalRange(string Stream, Guid Epoch, long After, long Through, int Maximum) : IBindValue
{
    internal object?[] Values => [Stream, Epoch, After, Through, Maximum];
    public object Bind() => Values;
}

internal readonly record struct ReadFuturesItiSource(string Stream, Guid Epoch, long Ordinal) : IBindValue
{
    internal object?[] Values => [Stream, Epoch, Ordinal];
    public object Bind() => Values;
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct CheckpointFuturesItiInput(string Stream, long InputId, long Version) : IBindValue
{
    internal object?[] Values => [Stream, InputId, Version];
    public object Bind() => Values;
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct BindFuturesItiRoot(Guid Root) : IBindValue
{
    internal object?[] Values => [Root];
    public object Bind() => Values;
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct ReadFuturesItiBridge(string Stream, Guid Prior, long Ordinal, long Sequence) : IBindValue
{
    internal object?[] Values => [Stream, Prior, Ordinal, Sequence];
    public object Bind() => Values;
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct BridgeFuturesItiEpoch(string Stream, Guid Prior, long Ordinal, long Sequence, Guid Next) : IBindValue
{
    internal object?[] Values => [Stream, Prior, Ordinal, Sequence, Next];
    public object Bind() => Values;
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct SealFuturesItiEpoch(string Stream, Guid Epoch, long Ordinal, long Sequence) : IBindValue
{
    internal object?[] Values => [Stream, Epoch, Ordinal, Sequence];
    public object Bind() => Values;
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct AppendFuturesItiInputs(IReadOnlyList<TomasAI.IFM.Shared.EventSourcing.ViewModels.FuturesItiJournalInput> Inputs) : IBindValue
{
    internal object?[] Values => [Inputs.Select(input => input.CommandId).ToArray(), Inputs.Select(input => input.Stream).ToArray(),
        Inputs.Select(input => input.Dataset).ToArray(), Inputs.Select(input => input.PublisherId).ToArray(),
        Inputs.Select(input => input.InstrumentId).ToArray(), Inputs.Select(input => input.Epoch).ToArray(),
        Inputs.Select(input => input.Ordinal).ToArray(), Inputs.Select(input => input.MarketTicks).ToArray(),
        Inputs.Select(input => input.Payload).ToArray()];
    public object Bind() => Values;
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct ResidentFenceValues(long Fence) : IBindValue
{
    internal object?[] Values => [Fence];
    public object Bind() => Values;
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct ReadEventTypePage(string EventName, long AfterEventId, int Limit) : IBindValue
{
    public object Bind() => Values(Text(EventName), Bigint(AfterEventId), Integer(Limit));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct ReadActorStreamNames(string Actor, string After, int Limit) : IBindValue
{
    public object Bind() => Values(Text(Actor), Text(After), Integer(Limit));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct ReadRequiredProjectionAuditPage(long afterEventId, long throughEventId, int limit) : IBindValue
{
    public object Bind() => Values(Bigint(afterEventId), Bigint(throughEventId), Integer(limit));
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct ReadEventLogOwnershipPair(long firstEventId, long secondEventId) : IBindValue
{
    public object Bind() => Values(Bigint(firstEventId), Bigint(secondEventId));
}
