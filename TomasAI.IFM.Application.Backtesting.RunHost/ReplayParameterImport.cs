using System.Security.Cryptography;
using System.Text;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public enum ReplayParameterImportOperation { CreateDraft, SaveDraft, Publish, Assign }

/// <summary>Original typed parameter data and explicit owner revision. Steps retain the full version chain.</summary>
[MessagePackObject]
public sealed record ReplayParameterImportStep([property: Key(0)] string Id, [property: Key(1)] ReplayParameterImportOperation Operation,
    [property: Key(2)] long ExpectedRevision, [property: Key(3)] ParameterSetVersion Version,
    [property: Key(4)] DateTimeOffset AvailableAtUtc, [property: Key(5)] ParameterAssignmentScope? Scope = null);

[MessagePackObject]
public sealed record ReplayParameterImportPlan([property: Key(0)] int Version, [property: Key(1)] ReplayParameterImportStep[] Steps);

public sealed class ReplayParameterImportArchive
{
    readonly byte[] bytes;
    public string Sha256 { get; }
    static readonly MessagePackSerializerOptions Options = MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData);
    public ReplayParameterImportArchive(ReadOnlySpan<byte> input, string expectedSha256)
    {
        if (input.Length is 0 or > 32 * 1024 * 1024) throw new InvalidDataException("HARNESS.PARAMETERS.ARCHIVE_SIZE");
        bytes = input.ToArray(); Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (Sha256 != expectedSha256) throw new InvalidDataException("HARNESS.PARAMETERS.ARCHIVE_HASH");
        var plan = Read();
        if (plan.Version != 1 || plan.Steps is not { Length: > 0 and <= 4096 }
            || !MessagePackSerializer.Serialize(plan, Options).AsSpan().SequenceEqual(bytes))
            throw new InvalidDataException("HARNESS.PARAMETERS.ARCHIVE_SCHEMA");
    }
    public ReplayParameterImportPlan Read() => MessagePackSerializer.Deserialize<ReplayParameterImportPlan>(bytes, Options);
    public static byte[] Write(ReplayParameterImportPlan plan) => MessagePackSerializer.Serialize(plan, Options);
}

public sealed record ReplayParameterImportReceipt(string StepId, Guid CommandId, ParameterVersionRef Reference,
    ParameterVersionStatus Status, long CatalogRevision);

/// <summary>Imports authored versions through the ordinary command API and reads original committed results.
/// It never populates a runtime cache, marks a startup generation ready, or executes a strategy.</summary>
public sealed class ReplayParameterImport(IParameterSetsApi api, ReplayTimeProvider clock)
{
    public async Task<ReplayParameterImportReceipt[]> ImportAsync(ReplayParameterImportArchive archive, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(archive);
        var input = archive.Read().Steps; var artifactSha256 = archive.Sha256;
        if (clock.ReplayFrameId is null) throw new InvalidOperationException("HARNESS.PARAMETERS.FRAME_REQUIRED");
        if (!TomasAI.IFM.Application.Backtesting.CaseData.HarnessCaseReader.Hash(artifactSha256)
            || input.Length is < 1 or > 4096) throw new InvalidDataException("HARNESS.PARAMETERS.PLAN_IDENTITY");
        if (input.Any(step => step is null || step.Version?.Reference is null))
            throw new InvalidDataException("HARNESS.PARAMETERS.STEP_NULL");
        // Validate and detach every payload before any command is sent. The artifact loader owns authentication.
        var steps = input.Select(step => step with { Version = step.Version with {
            Parameters = step.Version.Parameters is {} parameters ? ParameterValueCodec.Snapshot(parameters) : null } }).ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var versions = new Dictionary<Guid, int>();
        var revisions = new Dictionary<Guid, long>();
        var assignments = new HashSet<Guid>();
        var published = new HashSet<ParameterVersionRef>();
        var availableThrough = DateTimeOffset.MinValue;
        foreach (var step in steps)
        {
            var version = step.Version; var reference = version.Reference;
            if (string.IsNullOrWhiteSpace(step.Id) || !ids.Add(step.Id) || !Enum.IsDefined(step.Operation)
                || step.ExpectedRevision < 0
                || step.AvailableAtUtc.Offset != TimeSpan.Zero || step.AvailableAtUtc > clock.GetUtcNow() || step.AvailableAtUtc < availableThrough
                || reference.SetId == Guid.Empty || reference.Version < 1 || version.Parameters is not {} values
                || values.SetId != reference.SetId || values.Version != reference.Version || values.ComponentCode != reference.ComponentCode
                || values.SchemaVersion != version.SchemaVersion || ParameterValueCodec.Hash(values) != reference.PayloadSha256
                || version.ReferenceCodec != ParameterValueCodec.Codec || !Enum.IsDefined(version.Status) || version.Status == ParameterVersionStatus.Retired
                || version.CreatedAtUtc.Kind != DateTimeKind.Utc || version.CreatedAtUtc > step.AvailableAtUtc.UtcDateTime
                || version.PublishedAtUtc > step.AvailableAtUtc.UtcDateTime)
                throw new InvalidDataException("HARNESS.PARAMETERS.STEP_INVALID:" + step.Id);
            availableThrough = step.AvailableAtUtc;
            if (step.Operation == ReplayParameterImportOperation.Assign)
            {
                if (step.Scope is null || step.ExpectedRevision != 0 || !published.Contains(reference)
                    || !assignments.Add(ParameterAssignmentPolicyModel.AssignmentId(step.Scope)))
                    throw new InvalidDataException("HARNESS.PARAMETERS.ASSIGNMENT_CHAIN_INVALID:" + step.Id);
                ParameterAssignmentPolicyModel.Validate(step.Scope, version);
                continue;
            }
            if (step.Scope is not null || step.ExpectedRevision != revisions.GetValueOrDefault(reference.SetId))
                throw new InvalidDataException("HARNESS.PARAMETERS.OWNER_REVISION_INVALID:" + step.Id);
            var previous = versions.GetValueOrDefault(reference.SetId);
            if (step.Operation == ReplayParameterImportOperation.CreateDraft && (previous != 0 || reference.Version != 1)
                || step.Operation == ReplayParameterImportOperation.SaveDraft && (previous == 0 || reference.Version != previous + 1)
                || step.Operation == ReplayParameterImportOperation.Publish && previous != reference.Version)
                throw new InvalidDataException("HARNESS.PARAMETERS.VERSION_CHAIN_MISSING:" + step.Id);
            if (step.Operation != ReplayParameterImportOperation.Publish) versions[reference.SetId] = reference.Version;
            else published.Add(reference);
            revisions[reference.SetId] = checked(step.ExpectedRevision + 1);
        }
        var receipts = new List<ReplayParameterImportReceipt>();
        foreach (var step in steps)
        {
            token.ThrowIfCancellationRequested();
            if (clock.ReplayFrameId is null) throw new InvalidOperationException("HARNESS.PARAMETERS.FRAME_REQUIRED");
            var version = step.Version; var reference = version.Reference;
            // Source step identity, run/generation and immutable source hash own retry identity. Labels do not.
            var commandId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"HarnessParameterImport.v1/{clock.Identity.RunId:N}/{clock.Identity.Generation}/{artifactSha256}/{step.Id}")).AsSpan(0,16));
            var entity = new ParameterSetEntityId(reference.SetId);
            if (step.Operation == ReplayParameterImportOperation.Assign)
            {
                var scope = step.Scope!; var assignmentId = ParameterAssignmentPolicyModel.AssignmentId(scope);
                var assigned = await api.AssignAsync(new() { CommandId = commandId, EntityId = new(assignmentId),
                    Scope = scope, Reference = reference, ExpectedRevision = step.ExpectedRevision }, token).ConfigureAwait(false);
                if (!assigned.Success) throw new InvalidOperationException("HARNESS.PARAMETERS.ASSIGNMENT_REJECTED:" + step.Id + ":" + assigned.ErrorMessage);
                var readAssignment = await api.AssignmentAsync(scope, token).ConfigureAwait(false);
                var actualAssignment = readAssignment.Value?.Assignment;
                if (!readAssignment.Success || actualAssignment is not { Enabled: true }
                    || actualAssignment.AssignmentId != assignmentId || actualAssignment.Scope != scope
                    || actualAssignment.Revision != step.ExpectedRevision + 1 || readAssignment.Value!.Revision != actualAssignment.Revision
                    || actualAssignment.Reference != reference || actualAssignment.ApplicationPolicy != ParameterApplicationPolicy.NextStartup
                    || actualAssignment.CreatedAtUtc > clock.GetUtcNow().UtcDateTime)
                    throw new InvalidDataException("HARNESS.PARAMETERS.COMMITTED_ASSIGNMENT_MISMATCH:" + step.Id);
                receipts.Add(new(step.Id, commandId, reference, ParameterVersionStatus.Published, actualAssignment.Revision));
                continue;
            }
            IParameterSetMutation command = step.Operation switch {
                ReplayParameterImportOperation.CreateDraft => new CreateParameterSetCommand {
                    CommandId = commandId, EntityId = entity, ExpectedRevision = step.ExpectedRevision,
                    Version = reference.Version, ComponentCode = reference.ComponentCode, Name = version.Name,
                    Description = version.Description, SchemaVersion = version.SchemaVersion, Parameters = version.Parameters },
                ReplayParameterImportOperation.SaveDraft => new SaveParameterDraftCommand {
                    CommandId = commandId, EntityId = entity, ExpectedRevision = step.ExpectedRevision,
                    Version = reference.Version, ComponentCode = reference.ComponentCode, Name = version.Name,
                    Description = version.Description, SchemaVersion = version.SchemaVersion, Parameters = version.Parameters },
                ReplayParameterImportOperation.Publish => new PublishParameterVersionCommand {
                    CommandId = commandId, EntityId = entity, ExpectedRevision = step.ExpectedRevision,
                    Version = reference.Version, ComponentCode = reference.ComponentCode, Name = version.Name,
                    Description = version.Description, SchemaVersion = version.SchemaVersion },
                _ => throw new InvalidOperationException("HARNESS.PARAMETERS.OPERATION_UNSUPPORTED") };
            ServiceResult<GuidResult> result = command switch {
                CreateParameterSetCommand create => await api.CreateAsync(create, token),
                SaveParameterDraftCommand save => await api.SaveAsync(save, token),
                PublishParameterVersionCommand publish => await api.PublishAsync(publish, token),
                _ => throw new InvalidOperationException("HARNESS.PARAMETERS.OPERATION_UNSUPPORTED") };
            if (!result.Success) throw new InvalidOperationException("HARNESS.PARAMETERS.COMMAND_REJECTED:" + step.Id + ":" + result.ErrorMessage);
            // A command success alone is insufficient, including on interrupted retry. Never repair a mismatch by changing expected data.
            var read = await api.VersionAsync(reference, token).ConfigureAwait(false);
            var state = await api.StateAsync(reference.SetId, token).ConfigureAwait(false);
            var operation = state.Value?.Operations.SingleOrDefault(value => value.OperationId == commandId);
            var expected = step.Operation == ReplayParameterImportOperation.Publish ? ParameterVersionStatus.Published : ParameterVersionStatus.Draft;
            if (!state.Success || operation is null || operation.Reference != reference || operation.Revision != step.ExpectedRevision + 1
                || operation.RequestSha256 != ParameterMutationModel.RequestHash(command)
                || !read.Success || read.Value is not {} actual || actual.Reference != reference
                || (actual.Status != expected && !(expected == ParameterVersionStatus.Draft && actual.Status == ParameterVersionStatus.Published))
                || actual.Parameters is null || ParameterValueCodec.Hash(actual.Parameters) != reference.PayloadSha256
                || actual.SchemaVersion != version.SchemaVersion || actual.Name != version.Name || actual.Description != version.Description
                || actual.CatalogRevision < operation.Revision || actual.CreatedAtUtc > clock.GetUtcNow().UtcDateTime
                || actual.PublishedAtUtc > clock.GetUtcNow().UtcDateTime)
                throw new InvalidDataException("HARNESS.PARAMETERS.COMMITTED_RESULT_MISMATCH:" + step.Id);
            receipts.Add(new(step.Id, commandId, actual.Reference, expected, operation.Revision));
        }
        foreach (var group in steps.Where(step => step.Operation != ReplayParameterImportOperation.Assign).GroupBy(step => step.Version.Reference.SetId))
        {
            var final = await api.StateAsync(group.Key, token).ConfigureAwait(false);
            if (!final.Success || final.Value?.Revision != group.Max(step => step.ExpectedRevision) + 1)
                throw new InvalidDataException("HARNESS.PARAMETERS.UNEXPECTED_FINAL_REVISION");
        }
        return receipts.ToArray();
    }
}
