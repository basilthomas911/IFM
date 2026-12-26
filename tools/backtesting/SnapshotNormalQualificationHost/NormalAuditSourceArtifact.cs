using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using Ifm.SnapshotControllerProbe;
namespace Ifm.SnapshotNormalQualification;

public sealed record NormalAuditEncodedSource(string Kind, long OriginalEventVersion, long OriginalStreamRevision,
    string EncodedSha256, string EncodedBase64);
public sealed record NormalAuditSourceArtifact(int Version, string Contract, WorkerPinnedFile OriginalAcceptedEvidence,
    WorkerPinnedFile ExpectedCase, ImmutableArray<NormalAuditEncodedSource> Sources,
    WorkerPinnedFile IndependentOpeningAcceptance, WorkerPinnedFile OfflineExtractionReceipt);
public sealed record NormalAuditDecodedSources(NormalAuditSourceArtifact Artifact,
    EsDailySnapshotCase ExpectedCase, ImmutableArray<EsDailyAuditEvent> Sources);

/// <summary>Lossless committed audit inputs. No strategy; local numeric storage IDs are reassigned by the real store.</summary>
public static class NormalAuditSourceArtifactReader
{
    public static NormalAuditDecodedSources Read(WorkerPinnedFile pin, string inputRoot, NormalAuditComponentProfile profile)
    {
        WorkerV2Files.Within(inputRoot, pin.Path); WorkerV2Files.Verify(pin);
        var artifact = WorkerV2Files.ReadJson<NormalAuditSourceArtifact>(pin.Path, profile.Manifest.MaximumArtifactBytes);
        if (artifact.Version != 1 || artifact.Contract != "NormalAuditCommittedSources.v1" || artifact.Sources.IsDefaultOrEmpty
            || artifact.Sources.Length > profile.Manifest.MaximumEvents)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.SOURCE_ARTIFACT");
        WorkerV2Files.Within(inputRoot, artifact.OriginalAcceptedEvidence.Path);
        WorkerV2Files.Within(inputRoot, artifact.ExpectedCase.Path);
        WorkerV2Files.Verify(artifact.OriginalAcceptedEvidence); WorkerV2Files.Verify(artifact.ExpectedCase);
        WorkerV2Files.Within(inputRoot, artifact.IndependentOpeningAcceptance.Path);
        WorkerV2Files.Within(inputRoot, artifact.OfflineExtractionReceipt.Path);
        WorkerV2Files.Verify(artifact.IndependentOpeningAcceptance);
        WorkerV2Files.Verify(artifact.OfflineExtractionReceipt);
        using var acceptance = System.Text.Json.JsonDocument.Parse(WorkerV2Files.Read(artifact.IndependentOpeningAcceptance.Path, 1048576));
        var report = acceptance.RootElement.GetProperty("Report");
        var inputs = acceptance.RootElement.GetProperty("Inputs");
        if (report.GetProperty("Schema").GetString() != "IFM.SP10.MorningBullOpeningVerification.v1"
            || !report.GetProperty("OpeningDecisionAccepted").GetBoolean()
            || report.GetProperty("Failures").GetArrayLength() != 0
            || report.GetProperty("ActualTargets").GetInt32() != 4 || report.GetProperty("ActualOperatorRecords").GetInt32() != 20
            || inputs.GetProperty("Case").GetProperty("Sha256").GetString() != artifact.ExpectedCase.Sha256
            || inputs.GetProperty("FinalObservation").GetProperty("Sha256").GetString() != artifact.OriginalAcceptedEvidence.Sha256
            || inputs.GetProperty("IndependentOracle").GetProperty("Sha256").GetString() != "0b461918355f78d807718617125b572ede91c9ad9be50fddfadf2e1bea21afef")
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.INDEPENDENT_OPENING_ACCEPTANCE_SUBJECT");
        var expected = System.Text.Json.JsonSerializer.Deserialize<EsDailySnapshotCase>(
            WorkerV2Files.Read(artifact.ExpectedCase.Path, profile.Manifest.Payload.MaximumCaseBytes), EsDailySnapshotJson.CreateOptions())
            ?? throw new InvalidDataException("NORMAL.AUDIT_PROBE.EXPECTED_CASE_REQUIRED");
        if (expected.Profile != EsDailyProfile.SnapshotDecision || expected.Snapshots.Length != 4
            || expected.Snapshots.Select(s => s.Identity.GroupId).Distinct().Count() != 1)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.ONE_ACTUAL_FOUR_TARGET_CASE_REQUIRED");
        var evidenceJson = EsDailySnapshotJson.CreateOptions();
        evidenceJson.PropertyNameCaseInsensitive = true;
        var accepted = System.Text.Json.JsonSerializer.Deserialize<PrivateSnapshotObservationResult>(
            WorkerV2Files.Read(artifact.OriginalAcceptedEvidence.Path, profile.Manifest.MaximumArtifactBytes), evidenceJson)
            ?? throw new InvalidDataException("NORMAL.AUDIT_PROBE.ACTUAL_ACCEPTED_SOURCE_EVIDENCE_REQUIRED");
        PrivateSnapshotObservation.RequireComplete(accepted);
        if (accepted.CaseId != expected.CaseId || accepted.SourceEvents.Length != artifact.Sources.Length)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.SOURCE_EVIDENCE_ROSTER");
        var output = ImmutableArray.CreateBuilder<EsDailyAuditEvent>();
        foreach (var row in artifact.Sources)
        {
            if (row.OriginalEventVersion <= 0 || row.OriginalStreamRevision <= 0)
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.ORIGINAL_SOURCE_RECEIPT_REQUIRED");
            var bytes = Convert.FromBase64String(row.EncodedBase64);
            if (bytes.Length > profile.Limits.MaxBytes + 65536 || WorkerV2Files.Hash(bytes) != row.EncodedSha256)
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.SOURCE_ENVELOPE_PIN");
            var codec = EventLogMessagePackCodec.Shared;
            EsDailyAuditEvent source = row.Kind switch
            {
                nameof(EsDailyStrategySignalDecisionRecordedEvent) => codec.Deserialize<EsDailyStrategySignalDecisionRecordedEvent>(row.OriginalEventVersion, bytes),
                nameof(EsDailyStrategyPipelineDecisionRecordedEvent) => codec.Deserialize<EsDailyStrategyPipelineDecisionRecordedEvent>(row.OriginalEventVersion, bytes),
                nameof(EsDailyStrategyEvaluationFinalizedEvent) => codec.Deserialize<EsDailyStrategyEvaluationFinalizedEvent>(row.OriginalEventVersion, bytes),
                nameof(EsDailyStrategyEvaluationIncidentRecordedEvent) => codec.Deserialize<EsDailyStrategyEvaluationIncidentRecordedEvent>(row.OriginalEventVersion, bytes),
                nameof(EsDailyStrategySelectionGroupResolvedEvent) => codec.Deserialize<EsDailyStrategySelectionGroupResolvedEvent>(row.OriginalEventVersion, bytes),
                _ => throw new InvalidDataException("NORMAL.AUDIT_PROBE.NON_AUDIT_SOURCE_FORBIDDEN")
            };
            using (source.ReadPayload(profile.Limits)) { }
            var observed = accepted.SourceEvents.SingleOrDefault(s => s.EventId == source.Id);
            if (observed is null || observed.EventVersion != row.OriginalEventVersion || observed.Revision != row.OriginalStreamRevision
                || observed.Stream != source.AggregateId || observed.EncodedEventSha256 != row.EncodedSha256
                || observed.PayloadSha256 != source.PayloadSha256
                || observed.Type != source.GetType().AssemblyQualifiedName && observed.Type != source.GetType().FullName)
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.SOURCE_NOT_IN_ACCEPTED_OBSERVATION");
            if (source.Id == Guid.Empty || source.CommandId == Guid.Empty || source.AggregateId != EsDailyAuditEventFactory.StreamForGroup(expected.Snapshots[0].Identity.GroupId))
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.SOURCE_IDENTITY_OR_STREAM");
            var replay = source with { EventId = 0 };
            if (WorkerV2Files.Hash(codec.Serialize(replay)) != row.EncodedSha256)
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.ORIGINAL_REENCODING_NOT_EXACT");
            output.Add(replay);
        }
        if (output.Select(s => s.Id).Distinct().Count() != output.Count)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.DUPLICATE_SOURCE_IDENTITY");
        return new(artifact, expected, output.ToImmutable());
    }
}
