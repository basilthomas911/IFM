using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;

namespace Ifm.SnapshotControllerProbe;

public sealed record PrivateSnapshotObservationLimits(int MaxRowsPerTable, int MaxTotalRows,
    long MaxPayloadBytes, TimeSpan Timeout, int MaxTables = 64, int MaxDiagnostics = 128);
public sealed record PrivateSnapshotTableObservation(string Schema, string Table, int Rows, string[] RowSha256);
public sealed record PrivateSnapshotSourceObservation(Guid EventId, string Type, string Stream, long Revision,
    long EventVersion, string PayloadSchema, string PayloadSha256, string EncodedEventSha256, string PayloadJson);
public sealed record PrivateSnapshotEvaluationObservation(string EvaluationId, string? SnapshotHash, string ExpectedSnapshotHash,
    EsDailyStrategySnapshot? Snapshot, EsDailyOperatorResult[] Operators,
    EsDailyStrategyEvaluationFinalized? Finalization, bool SnapshotProjected, int OperatorsProjected,
    bool FinalizationProjected, string? ActualRecordingState);
public sealed record PrivateSnapshotObservationResult(int Version, string CaseId, string State,
    string Database, string DatabaseOwner, string? OwnershipMarker, bool ReadOnly, string Isolation,
    bool ObservedAllTables, bool AuditSourceComplete, bool ReadModelsComplete,
    bool NoFinancialMutation, bool HasFinancialEffects, bool HasUnclassifiedRows,
    string FinancialStateSha256, string SchemaSha256, string SequencesSha256,
    int ExpectedEvaluations, long TotalRows, long ObservedRowBytes,
    PrivateSnapshotTableObservation[] Tables, PrivateSnapshotSourceObservation[] SourceEvents,
    PrivateSnapshotEvaluationObservation[] Evaluations, string[] Diagnostics, string EvidenceSha256);

/// <summary>Read-only private-database observation. Never evaluates, appends, repairs or seeds data.
/// Resource ownership, executable permissions and actual worker join remain the caller's independent proof.</summary>
public static class PrivateSnapshotObservation
{
    static readonly JsonSerializerOptions Json = EsDailySnapshotJson.CreateOptions();
    static readonly Type[] AuditTypes = [typeof(EsDailyStrategySignalDecisionRecordedEvent),
        typeof(EsDailyStrategyPipelineDecisionRecordedEvent), typeof(EsDailyStrategyEvaluationFinalizedEvent),
        typeof(EsDailyStrategyEvaluationIncidentRecordedEvent), typeof(EsDailyStrategySelectionGroupResolvedEvent)];
    static readonly HashSet<string> SourceTables = new(StringComparer.Ordinal) {
        "public.event_log", "public.event_name_id", "public.event_stream_id",
        "trade.es_daily_strategy_signal_state", "trade.es_daily_strategy_operator_decision",
        "trade.es_daily_strategy_selection_group", "trade.es_daily_strategy_projection_source",
        "trade.es_daily_strategy_projection_event" };
    static readonly HashSet<string> EmptySourceTables = new(StringComparer.Ordinal) {
        "public.command_log", "public.event_aggregate_checkpoint", "public.event_projector_outbox",
        "public.event_projector_state", "public.event_projector_stream_checkpoint",
        "public.business_subscription_projection_receipt", "public.business_subscription_projection_issue",
        "public.risk_history_projection_progress", "public.risk_history_projection_receipt", "public.risk_history_projection_issue",
        "public.futures_iti_input_journal", "public.futures_iti_input_checkpoint", "public.futures_iti_journal_root",
        "public.futures_iti_epoch_seal", "public.futures_iti_epoch_bridge" };
    static readonly HashSet<string> SourceSequences = new(StringComparer.Ordinal) {
        "public.event_log_eventversion_seq", "public.event_name_id_eventnameid_seq", "public.entity_type_id_entitytypeid_seq" };

    public static async Task<PrivateSnapshotObservationResult> InspectAsync(string connectionString,
        EsDailySnapshotCase expectedCase, EsDailyCanonicalLimits limits,
        PrivateSnapshotObservationLimits bounds, CancellationToken token = default)
    {
        if (bounds.MaxTables is < 1 or > 128 || bounds.MaxRowsPerTable is < 1 or > 100000
            || bounds.MaxTotalRows < bounds.MaxRowsPerTable || bounds.MaxTotalRows > 1000000
            || bounds.MaxPayloadBytes is < 1 or > 268435456 || bounds.Timeout <= TimeSpan.Zero
            || bounds.Timeout > TimeSpan.FromMinutes(5) || bounds.MaxDiagnostics is < 1 or > 1024)
            throw new ArgumentOutOfRangeException(nameof(bounds));
        if (expectedCase.Profile is not (EsDailyProfile.SnapshotDecision or EsDailyProfile.StatefulSnapshotSequence or EsDailyProfile.SnapshotWorkflowResearchComparison)
            || expectedCase.Snapshots.IsDefaultOrEmpty) throw new InvalidDataException("SNAPSHOT.OBSERVER.SUPPLIED_NONFINANCIAL_CASE_REQUIRED");
        var state = new Observation(expectedCase, limits, bounds);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(bounds.Timeout);
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false,
            Timeout = Math.Max(1, (int)Math.Ceiling(bounds.Timeout.TotalSeconds)), CommandTimeout = Math.Max(1, (int)Math.Ceiling(bounds.Timeout.TotalSeconds)) };
        try {
            await using var db = new NpgsqlConnection(builder.ConnectionString); await db.OpenAsync(deadline.Token);
            await using var tx = await db.BeginTransactionAsync(IsolationLevel.RepeatableRead, deadline.Token);
            await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", db, tx)) await readOnly.ExecuteNonQueryAsync(deadline.Token);
            await state.ReadAsync(db, tx, deadline.Token); await tx.CommitAsync(deadline.Token);
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) { state.Diagnostic("PhysicalObservationTimeout"); }
        catch (NpgsqlException error) when (!token.IsCancellationRequested && error.InnerException is TimeoutException) { state.Diagnostic("PhysicalDatabaseObservationTimeout"); }
        return state.Result();
    }
    public static void RequireComplete(PrivateSnapshotObservationResult value)
    {
        if (!value.ObservedAllTables || !value.NoFinancialMutation || value.HasFinancialEffects
            || value.HasUnclassifiedRows || !value.AuditSourceComplete || !value.ReadModelsComplete)
            throw new InvalidDataException("SNAPSHOT.OBSERVER.POST_RUN_NOT_COMPLETE_OR_NOT_NONFINANCIAL");
    }

    sealed class Observation
    {
        readonly EsDailySnapshotCase expected; readonly EsDailyCanonicalLimits limits; readonly PrivateSnapshotObservationLimits bounds;
        readonly Dictionary<string, EsDailyStrategySnapshot> inputs; readonly HashSet<string> streams;
        readonly Dictionary<string, List<JsonElement>> rows = new(StringComparer.Ordinal);
        readonly List<PrivateSnapshotTableObservation> tables = []; readonly List<PrivateSnapshotSourceObservation> sources = [];
        readonly Dictionary<Guid, PrivateSnapshotSourceObservation> sourceById = [];
        readonly Dictionary<string, EsDailyStrategySnapshot> snapshots = new(StringComparer.Ordinal);
        readonly HashSet<string> initial = new(StringComparer.Ordinal);
        readonly Dictionary<string, EsDailyOperatorResult> operators = new(StringComparer.Ordinal);
        readonly Dictionary<string, string> operatorHashes = new(StringComparer.Ordinal);
        readonly Dictionary<string, EsDailyStrategyEvaluationFinalized> finalized = new(StringComparer.Ordinal);
        readonly Dictionary<string, string> finalizedHashes = new(StringComparer.Ordinal), sourceGroupHashes = new(StringComparer.Ordinal);
        readonly HashSet<string> projectedSnapshots = [], projectedOperators = [], projectedFinals = [], projectedGroups = [];
        readonly Dictionary<string, string> recording = new(StringComparer.Ordinal);
        readonly SortedSet<string> financial = new(StringComparer.Ordinal); readonly List<string> diagnostics = [];
        string database = "", owner = "", schemaHash = "", sequencesHash = ""; string? marker;
        bool allTables, sourceComplete, projectionComplete, hasFinancial, hasUnknown; long totalRows, bytes;

        public Observation(EsDailySnapshotCase expected, EsDailyCanonicalLimits limits, PrivateSnapshotObservationLimits bounds)
        {
            this.expected = expected; this.limits = limits; this.bounds = bounds;
            inputs = expected.Snapshots.ToDictionary(s => s.Identity.EvaluationId, StringComparer.Ordinal);
            streams = expected.Snapshots.Select(s => EsDailyAuditEventFactory.StreamForGroup(s.Identity.GroupId)).ToHashSet(StringComparer.Ordinal);
        }
        public void Diagnostic(string code) { if (diagnostics.Count < bounds.MaxDiagnostics) diagnostics.Add(code); }
        void Unknown(string code, string actual) { hasUnknown = true; financial.Add("Unknown:" + code + ":" + Hash(Encoding.UTF8.GetBytes(actual))); Diagnostic(code); }
        void Financial(string code, string actual) { hasFinancial = true; financial.Add("Financial:" + code + ":" + Hash(Encoding.UTF8.GetBytes(actual))); Diagnostic(code); }
        void Account(long count) { bytes = checked(bytes + count); if (bytes > bounds.MaxPayloadBytes) throw new InvalidDataException("SNAPSHOT.OBSERVER.BYTE_BOUND"); }
        NpgsqlCommand Command(string sql, NpgsqlConnection db, NpgsqlTransaction tx) => new(sql, db, tx) { CommandTimeout = Math.Max(1, (int)Math.Ceiling(bounds.Timeout.TotalSeconds)) };
        async Task<string> Scalar(string sql, NpgsqlConnection db, NpgsqlTransaction tx, CancellationToken token)
        {
            await using var command = Command(sql, db, tx); var value = (string?)await command.ExecuteScalarAsync(token) ?? throw new InvalidDataException("SNAPSHOT.OBSERVER.METADATA_MISSING");
            Account(Encoding.UTF8.GetByteCount(value)); return value;
        }
        public async Task ReadAsync(NpgsqlConnection db, NpgsqlTransaction tx, CancellationToken token)
        {
            var identity = await Scalar("SELECT to_jsonb(t)::text FROM (SELECT datname,pg_get_userbyid(datdba) AS owner,shobj_description(oid,'pg_database') AS marker FROM pg_database WHERE datname=current_database()) t", db, tx, token);
            using (var document = JsonDocument.Parse(identity)) { database = Text(document.RootElement, "datname"); owner = Text(document.RootElement, "owner"); marker = NullableText(document.RootElement, "marker"); }
            var roster = new List<(string Schema, string Table)>();
            await using (var command = Command("SELECT schemaname,tablename FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') AND schemaname NOT LIKE 'pg_toast%' ORDER BY schemaname,tablename LIMIT @maximum", db, tx)) {
                command.Parameters.AddWithValue("maximum", bounds.MaxTables + 1); await using var reader = await command.ExecuteReaderAsync(token);
                while (await reader.ReadAsync(token)) { if (roster.Count >= bounds.MaxTables) throw new InvalidDataException("SNAPSHOT.OBSERVER.TABLE_BOUND"); roster.Add((reader.GetString(0), reader.GetString(1))); }
            }
            var columns = await Scalar("SELECT COALESCE(jsonb_agg(to_jsonb(t) ORDER BY table_schema,table_name,ordinal_position),'[]'::jsonb)::text FROM (SELECT table_schema,table_name,column_name,ordinal_position,data_type,udt_schema,udt_name,is_nullable,column_default,is_identity,identity_generation FROM information_schema.columns WHERE table_schema NOT IN ('pg_catalog','information_schema') AND table_schema NOT LIKE 'pg_toast%') t", db, tx, token);
            var constraints = await Scalar("SELECT COALESCE(jsonb_agg(to_jsonb(t) ORDER BY schema_name,table_name,constraint_name),'[]'::jsonb)::text FROM (SELECT n.nspname AS schema_name,c.relname AS table_name,k.conname AS constraint_name,pg_get_constraintdef(k.oid,true) AS definition FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname NOT LIKE 'pg_toast%') t", db, tx, token);
            schemaHash = Hash(Encoding.UTF8.GetBytes(columns + "\n" + constraints)); var quote = new NpgsqlCommandBuilder();
            foreach (var table in roster) {
                var name = table.Schema + "." + table.Table; var actual = new List<JsonElement>(); var hashes = new List<string>();
                await using var command = Command("SELECT octet_length(to_jsonb(t)::text),CASE WHEN octet_length(to_jsonb(t)::text)<=@bytes THEN to_jsonb(t)::text END FROM " + quote.QuoteIdentifier(table.Schema) + "." + quote.QuoteIdentifier(table.Table) + " t LIMIT @maximum", db, tx);
                command.Parameters.AddWithValue("bytes", bounds.MaxPayloadBytes); command.Parameters.AddWithValue("maximum", bounds.MaxRowsPerTable + 1);
                await using var reader = await command.ExecuteReaderAsync(token);
                while (await reader.ReadAsync(token)) {
                    if (actual.Count >= bounds.MaxRowsPerTable || ++totalRows > bounds.MaxTotalRows) throw new InvalidDataException("SNAPSHOT.OBSERVER.ROW_BOUND");
                    Account(reader.GetInt32(0)); if (reader.IsDBNull(1)) throw new InvalidDataException("SNAPSHOT.OBSERVER.ROW_BYTE_BOUND");
                    var text = reader.GetString(1); using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = limits.MaxDepth }); actual.Add(document.RootElement.Clone()); hashes.Add(Hash(Encoding.UTF8.GetBytes(text)));
                }
                hashes.Sort(StringComparer.Ordinal); tables.Add(new(table.Schema, table.Table, actual.Count, hashes.ToArray())); rows.Add(name, actual);
                if (!SourceTables.Contains(name) && (!EmptySourceTables.Contains(name) || actual.Count != 0)) Unknown("UnexpectedTableOrNonAuditRows:" + name, JsonSerializer.Serialize(new { Name = name, Rows = hashes }));
            }
            await ObserveSequences(db, tx, quote, token); ClassifySources(); ClassifyReadModels(); allTables = true;
        }
        async Task ObserveSequences(NpgsqlConnection db, NpgsqlTransaction tx, NpgsqlCommandBuilder quote, CancellationToken token)
        {
            var definitions = await Scalar("SELECT COALESCE(jsonb_agg(to_jsonb(t) ORDER BY schemaname,sequencename),'[]'::jsonb)::text FROM pg_sequences t WHERE schemaname NOT IN ('pg_catalog','information_schema')", db, tx, token);
            using var document = JsonDocument.Parse(definitions); var evidence = new List<object>();
            if (document.RootElement.GetArrayLength() > bounds.MaxTables) throw new InvalidDataException("SNAPSHOT.OBSERVER.SEQUENCE_BOUND");
            foreach (var row in document.RootElement.EnumerateArray()) {
                var schema = Text(row, "schemaname"); var name = Text(row, "sequencename"); await using var command = Command("SELECT last_value::text,is_called FROM " + quote.QuoteIdentifier(schema) + "." + quote.QuoteIdentifier(name), db, tx);
                await using var reader = await command.ExecuteReaderAsync(token); if (!await reader.ReadAsync(token)) throw new InvalidDataException("SNAPSHOT.OBSERVER.SEQUENCE_ABSENT");
                var actual = new { Schema = schema, Name = name, LastValue = reader.GetString(0), IsCalled = reader.GetBoolean(1), Definition = row.Clone() }; evidence.Add(actual);
                var emptyJournalIdentity = schema + "." + name == "public.futures_iti_input_journal_input_id_seq"
                    && rows.ContainsKey("public.futures_iti_input_journal") && !Rows("public.futures_iti_input_journal").Any()
                    && actual.LastValue == "1" && !actual.IsCalled && Text(row, "data_type") == "bigint"
                    && Long(row, "start_value") == 1 && Long(row, "increment_by") == 1 && Long(row, "min_value") == 1
                    && Long(row, "max_value") == long.MaxValue && Long(row, "cache_size") == 1 && !row.GetProperty("cycle").GetBoolean();
                if (!SourceSequences.Contains(schema + "." + name) && !emptyJournalIdentity) Unknown("UnexpectedSequence:" + schema + "." + name, JsonSerializer.Serialize(actual));
            }
            sequencesHash = Hash(JsonSerializer.SerializeToUtf8Bytes(evidence));
        }
        IEnumerable<JsonElement> Rows(string table) => rows.GetValueOrDefault(table, []);
        bool Identity(EsDailyIdentity identity, string snapshotHash) => inputs.TryGetValue(identity.EvaluationId, out var value)
            && identity == value.Identity && snapshotHash == EsDailySnapshotWire.Hash(value, limits);
        void Snapshot(EsDailyStrategySnapshot value)
        {
            var hash = EsDailySnapshotWire.Hash(value, limits);
            if (!Identity(value.Identity, hash) || value.SnapshotHash != hash) throw new InvalidDataException("Snapshot scope or original input hash mismatch");
            snapshots[value.Identity.EvaluationId] = value;
        }
        void ValidateGroup(EsDailySelectionGroupEvidence group)
        {
            if (!EsDailyContractStructure.IsSupported(group.Schema, "SelectionGroupEvidence") || !streams.Contains(EsDailyAuditEventFactory.StreamForGroup(group.GroupId))) throw new InvalidDataException("Unexpected group");
            var peers = inputs.Values.Where(s => s.Identity.GroupId == group.GroupId).ToArray();
            if (peers.Length != 4 || peers.Any(s => s.Identity.Namespace != group.Namespace || s.Identity.EvaluationScopeId != group.EvaluationScopeId || s.Identity.OriginalTriggerId != group.OriginalTriggerId)) throw new InvalidDataException("Group scope mismatch");
            var raw = JsonSerializer.SerializeToElement(group, Json); var body = raw.EnumerateObject().Where(p => p.Name != "contentHash").ToDictionary(p => p.Name, p => p.Value.Clone());
            if (EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(body)), limits) != group.ContentHash) throw new InvalidDataException("Group hash mismatch");
        }
        void SourceGroup(EsDailySelectionGroupEvidence group)
        {
            ValidateGroup(group);
            if (sourceGroupHashes.TryGetValue(group.GroupId, out var prior) && prior != group.ContentHash) throw new InvalidDataException("Conflicting group");
            sourceGroupHashes[group.GroupId] = group.ContentHash;
        }
        void ClassifySources()
        {
            var names = new Dictionary<long, string>(); var streamNames = new Dictionary<long, (string Name, long Head)>();
            foreach (var row in Rows("public.event_name_id")) {
                var type = Text(row, "eventtypename");
                if (FindType(type) is not { } declared || Long(row, "eventnameid") <= 0 || Text(row, "eventname") != declared.Name) ForbiddenGeneric("UnknownOrFinancialEventCatalogType", type, row.GetRawText());
                names[Long(row, "eventnameid")] = type;
            }
            foreach (var row in Rows("public.event_stream_id")) {
                var name = Text(row, "eventstream"); if (!streams.Contains(name) || Long(row, "eventstreamid") <= 0 || Long(row, "currentversion") < 0) Unknown("UnexpectedEventStreamScope", row.GetRawText()); streamNames[Long(row, "eventstreamid")] = (name, Long(row, "currentversion"));
            }
            foreach (var row in Rows("public.event_log")) {
                try {
                    if (!names.TryGetValue(Long(row, "eventnameid"), out var name) || FindType(name) is not { } type
                        || !streamNames.TryGetValue(Long(row, "eventstreamid"), out var stream) || !streams.Contains(stream.Name)) throw new InvalidDataException("Unsupported event type or scope");
                    var encoded = Bytea(row, "eventpayload"); var version = Long(row, "eventversion"); var revision = Long(row, "streamversion");
                    var audit = Decode(type, version, encoded);
                    if (audit.AggregateId != stream.Name || audit.CommandId != Guid.Parse(Text(row, "commandid")) || audit.Id == Guid.Empty || revision < 1 || version < 1) throw new InvalidDataException("Source envelope metadata mismatch");
                    using var payload = audit.ReadPayload(limits); var raw = payload.RootElement; _ = EsDailyCanonical.Encode(EsDailyCanonical.FromJson(raw), limits);
                    var schema = raw.GetProperty("schema");
                    if (Text(schema, "name") != audit.PayloadSchemaName || audit.PayloadSchemaName != type.Name[..^5]
                        || schema.GetProperty("major").GetInt32() != 1 || schema.GetProperty("minor").GetInt32() != 0
                        || Text(schema, "encodingVersion") != EsDailyCanonical.Version || Guid.Parse(Text(raw, "eventId")) != audit.Id) throw new InvalidDataException("Unsupported audit payload schema");
                    ReadSourcePayload(type, raw);
                    var observed = new PrivateSnapshotSourceObservation(audit.Id, name, stream.Name, revision, version, audit.PayloadSchemaName, audit.PayloadSha256, Hash(encoded), raw.GetRawText());
                    if (!sourceById.TryAdd(audit.Id, observed)) throw new InvalidDataException("Duplicate source identity"); sources.Add(observed);
                } catch (Exception error) when (ObservedDataFailure(error)) { Unknown("UnclassifiedGenericEventRow", row.GetRawText()); }
            }
            var contiguous = true;
            foreach (var stream in streamNames.Values) {
                var ordered = sources.Where(s => s.Stream == stream.Name).OrderBy(s => s.Revision).ToArray();
                if (ordered.Length != stream.Head || ordered.Where((s, i) => s.Revision != i + 1).Any()) { contiguous = false; Diagnostic("SourceRevisionGapOrHeadMismatch"); }
            }
            sourceComplete = !hasUnknown && contiguous && inputs.Keys.All(id => initial.Contains(id) && snapshots.ContainsKey(id)
                && finalized.ContainsKey(id) && operators.Values.Count(r => r.Identity.EvaluationId == id) == 5);
            foreach (var final in finalized.Values) {
                var actual = operators.Values.Where(r => r.Identity.EvaluationId == final.Identity.EvaluationId).ToArray();
                if (!final.Aggregate.Finalized || final.TerminalResults.Length != 5 || actual.Length != 5 || final.TerminalResults.Select(r => r.Operator).Distinct().Count() != 5
                    || final.TerminalResults.Any(r => !actual.Any(a => a.DecisionId == r.DecisionId && a.Operator == r.Operator && operatorHashes[a.DecisionId] == r.ContentSha256))) { sourceComplete = false; Diagnostic("FinalizationReferencesIncompleteActualResults"); }
            }
            foreach (var evaluation in operators.Values.GroupBy(r => r.Identity.EvaluationId)) {
                var ordered = evaluation.OrderBy(r => r.Operator).ToArray();
                if (!ordered.Select(r => r.Operator).SequenceEqual(Enum.GetValues<EsDailyOperator>())) {
                    sourceComplete = false; Diagnostic("ActualOperatorRosterNotExact");
                }
                foreach (var result in ordered) {
                    var earlier = ordered.Where(r => r.Operator < result.Operator).ToArray();
                    var roster = Enumerable.Range(1, (int)result.Operator - 1).Select(value => (EsDailyOperator)value).ToArray();
                    var exact = !result.PreviousResults.IsDefault && result.PreviousResults.Length == roster.Length
                        && earlier.Select(r => r.Operator).SequenceEqual(roster)
                        && result.PreviousResults.Select(r => r.Operator).SequenceEqual(roster);
                    if (exact) {
                        for (var index = 0; index < roster.Length; index++) {
                            var actual = earlier[index]; var reference = result.PreviousResults[index];
                            if (reference.DecisionId != actual.DecisionId || reference.ContentSha256 != operatorHashes[actual.DecisionId]) { exact = false; break; }
                        }
                    }
                    if (!exact) {
                        sourceComplete = false; Diagnostic("ActualOperatorPriorChainIncomplete");
                    }
                }
            }
            if (!sourceComplete) Diagnostic("AuditSourcePartial");
        }
        void ForbiddenGeneric(string code, string typeName, string row)
        {
            // No dynamic type loading/deserialization of a financial or unknown business event.
            if (typeName.Contains(".Domain.Portfolio.", StringComparison.Ordinal) || typeName.Contains("Financial", StringComparison.Ordinal)
                || typeName.Contains("EsDailyTradeExecutionChanged", StringComparison.Ordinal) || typeName.Contains("OrderExecution", StringComparison.Ordinal)
                || typeName.Contains("Broker", StringComparison.Ordinal) || typeName.Contains("Position", StringComparison.Ordinal)) Financial("ForbiddenFinancialEventType", row);
            Unknown(code, row);
        }
        void ReadSourcePayload(Type type, JsonElement raw)
        {
            if (type == typeof(EsDailyStrategySignalDecisionRecordedEvent)) {
                var value = raw.Deserialize<EsDailyStrategySignalDecisionRecorded>(Json)!; Snapshot(value.Snapshot);
                if (!initial.Add(value.Snapshot.Identity.EvaluationId)) throw new InvalidDataException("Duplicate initial capture source");
            } else if (type == typeof(EsDailyStrategyPipelineDecisionRecordedEvent)) {
                var value = raw.Deserialize<EsDailyStrategyPipelineDecisionRecorded>(Json)!; Snapshot(value.Snapshot); var result = value.Result;
                if (!Identity(result.Identity, result.SnapshotHash) || !EsDailyContractStructure.ValidateTerminalResult(result, limits).IsEmpty) throw new InvalidDataException("Invalid actual operator tuple");
                var hash = EsDailyCanonical.Hash(EsDailyCanonical.FromJson(raw.GetProperty("result")), limits);
                if (!operators.TryAdd(result.DecisionId, result)) throw new InvalidDataException("Duplicate operator source result"); operatorHashes[result.DecisionId] = hash;
                if (result.GroupEvidence is { } group) SourceGroup(group);
            } else if (type == typeof(EsDailyStrategyEvaluationFinalizedEvent)) {
                var value = raw.Deserialize<EsDailyStrategyEvaluationFinalized>(Json)!;
                if (!Identity(value.Identity, value.SnapshotHash) || !finalized.TryAdd(value.Identity.EvaluationId, value)) throw new InvalidDataException("Unexpected finalization");
                finalizedHashes[value.Identity.EvaluationId] = EsDailyCanonical.Hash(EsDailyCanonical.FromJson(raw), limits);
                if (!value.FinancialReceipts.IsEmpty) Financial("ActualFinancialReceiptsInAudit", raw.GetRawText());
                if (value.Aggregate.FinancialEffect is not ("Unknown" or "None" or "NotObserved" or "NotDispatchedByProfile")) Financial("RecordedFinancialEffectInAudit", raw.GetRawText());
            } else if (type == typeof(EsDailyStrategySelectionGroupResolvedEvent)) SourceGroup(raw.Deserialize<EsDailyStrategySelectionGroupResolved>(Json)!.Evidence);
            else {
                var incident = raw.Deserialize<EsDailyStrategyEvaluationIncidentRecorded>(Json)!;
                if (incident.Identity is { } id && !inputs.ContainsKey(id.EvaluationId)) throw new InvalidDataException("Unexpected incident scope"); Diagnostic("ActualAuditIncident:" + incident.Category);
            }
        }
        void ClassifyReadModels()
        {
            foreach (var row in Rows("trade.es_daily_strategy_signal_state")) {
                try {
                    var id = Text(row, "evaluation_id"); var value = EsDailySnapshotWire.Deserialize(Encoding.UTF8.GetBytes(row.GetProperty("snapshot_data").GetRawText()), limits);
                    if (value.Identity.EvaluationId != id || !Identity(value.Identity, Text(row, "snapshot_hash")) || !snapshots.ContainsKey(id)
                        || Hash(Bytea(row, "snapshot_canonical")) != value.SnapshotHash || Text(row, "namespace") != value.Identity.Namespace
                        || Text(row, "scope_id") != value.Identity.EvaluationScopeId || Text(row, "strategy_code") != value.Identity.StrategyCode.ToString()
                        || Guid.Parse(Text(row, "trigger_id")) != value.Identity.OriginalTriggerId || Text(row, "group_id") != value.Identity.GroupId)
                        throw new InvalidDataException("Projected snapshot differs from actual source");
                    RequireOrigin(row); projectedSnapshots.Add(id); recording[id] = Text(row, "recording_state");
                    foreach (var link in row.GetProperty("operator_links").EnumerateObject()) {
                        if (!int.TryParse(link.Name, out var ordinal) || !operators.TryGetValue(Text(link.Value, "decisionId"), out var actual)
                            || actual.Identity.EvaluationId != id || (int)actual.Operator != ordinal || Text(link.Value, "executionStatus") != actual.ExecutionStatus.ToString()
                            || NullableText(link.Value, "businessDecision") != actual.BusinessDecision?.ToString()) throw new InvalidDataException("Operator links differ from actual source");
                    }
                    if (row.GetProperty("financial_links").GetArrayLength() != 0) Financial("FinancialLinksInReadModel", row.GetRawText());
                    if (row.GetProperty("finalized_data").ValueKind != JsonValueKind.Null) {
                        var raw = row.GetProperty("finalized_data");
                        if (!finalizedHashes.TryGetValue(id, out var hash) || EsDailyCanonical.Hash(EsDailyCanonical.FromJson(raw), limits) != hash) throw new InvalidDataException("Finalized projection/source mismatch"); projectedFinals.Add(id);
                    }
                } catch (Exception error) when (ObservedDataFailure(error)) { Unknown("UnclassifiedSignalProjection", row.GetRawText()); }
            }
            foreach (var row in Rows("trade.es_daily_strategy_operator_decision")) {
                try {
                    var id = Text(row, "decision_id"); var raw = row.GetProperty("result_data"); var value = raw.Deserialize<EsDailyOperatorResult>(Json) ?? throw new InvalidDataException("Result missing");
                    var canonical = EsDailyCanonical.Encode(EsDailyCanonical.FromJson(raw), limits);
                    if (!operators.TryGetValue(id, out var original) || original.Identity.EvaluationId != Text(row, "evaluation_id") || value.DecisionId != id
                        || (int)value.Operator != Long(row, "operator_ordinal") || value.Operator.ToString() != Text(row, "operator_name")
                        || value.ExecutionStatus.ToString() != Text(row, "execution_status") || value.BusinessDecision?.ToString() != NullableText(row, "business_decision")
                        || value.ReasonCode != Text(row, "reason_code") || value.Explanation != Text(row, "explanation")
                        || value.RecordingIdentity.ToString() != Text(row, "recording_identity") || value.EvaluatorVersion != Text(row, "evaluator_version")
                        || value.SnapshotHash != Text(row, "snapshot_hash") || Hash(canonical) != Text(row, "content_hash") || Hash(canonical) != operatorHashes[id]
                        || !canonical.SequenceEqual(Bytea(row, "result_canonical"))) throw new InvalidDataException("Operator projection/source/canonical mismatch");
                    RequireOrigin(row); projectedOperators.Add(id);
                } catch (Exception error) when (ObservedDataFailure(error)) { Unknown("UnclassifiedOperatorProjection", row.GetRawText()); }
            }
            foreach (var row in Rows("trade.es_daily_strategy_selection_group")) {
                try {
                    var group = row.GetProperty("group_evidence").Deserialize<EsDailySelectionGroupEvidence>(Json) ?? throw new InvalidDataException("Group missing"); ValidateGroup(group);
                    if (!sourceGroupHashes.TryGetValue(Text(row, "group_id"), out var hash) || hash != group.ContentHash || hash != Text(row, "content_hash")
                        || Hash(Bytea(row, "group_canonical")) != hash) throw new InvalidDataException("Group projection/source mismatch"); RequireOrigin(row); projectedGroups.Add(group.GroupId);
                } catch (Exception error) when (ObservedDataFailure(error)) { Unknown("UnclassifiedGroupProjection", row.GetRawText()); }
            }
            var projectedEvents = new HashSet<Guid>(); var progress = true;
            foreach (var row in Rows("trade.es_daily_strategy_projection_event")) {
                try {
                    var id = Guid.Parse(Text(row, "event_identity"));
                    if (!sourceById.TryGetValue(id, out var source) || source.Stream != Text(row, "stream") || source.Revision != Long(row, "revision")
                        || source.PayloadSha256 != Text(row, "payload_hash") || Hash(Bytea(row, "payload_utf8")) != source.PayloadSha256
                        || Text(row, "schema_name") != source.PayloadSchema) throw new InvalidDataException("Projection event not linked to exact committed audit");
                    projectedEvents.Add(id); if (Text(row, "projection_state") != "Projected") { progress = false; Diagnostic("ActualProjectionState:" + Text(row, "projection_state")); }
                } catch (Exception error) when (ObservedDataFailure(error)) { Unknown("UnclassifiedProjectionEvent", row.GetRawText()); }
            }
            var heads = sources.GroupBy(s => s.Stream).ToDictionary(g => g.Key, g => g.Max(s => s.Revision)); var checkpoints = new HashSet<string>();
            foreach (var row in Rows("trade.es_daily_strategy_projection_source")) {
                try {
                    var stream = Text(row, "stream");
                    if (!heads.TryGetValue(stream, out var head) || Long(row, "revision") > head) throw new InvalidDataException("Unexpected projection checkpoint");
                    var last = sources.SingleOrDefault(s => s.Stream == stream && s.Revision == Long(row, "revision"));
                    if (last is null || last.EventId != Guid.Parse(Text(row, "event_identity")) || last.PayloadSha256 != Text(row, "payload_hash")) throw new InvalidDataException("Projection checkpoint source mismatch");
                    if (last.Revision == head) checkpoints.Add(stream);
                } catch (Exception error) when (ObservedDataFailure(error)) { Unknown("UnclassifiedProjectionCheckpoint", row.GetRawText()); }
            }
            projectionComplete = sourceComplete && !hasUnknown && progress && sourceById.Keys.All(projectedEvents.Contains)
                && heads.Keys.All(checkpoints.Contains) && sourceGroupHashes.Keys.All(projectedGroups.Contains) && inputs.Keys.All(id => projectedSnapshots.Contains(id) && projectedFinals.Contains(id)
                    && operators.Values.Count(r => r.Identity.EvaluationId == id && projectedOperators.Contains(r.DecisionId)) == 5);
            if (!projectionComplete) Diagnostic("ReadModelsPartial");
        }
        void RequireOrigin(JsonElement row)
        {
            if (!sourceById.TryGetValue(Guid.Parse(Text(row, "origin_event")), out var source)
                || source.Stream != Text(row, "origin_stream") || source.Revision != Long(row, "origin_revision")) throw new InvalidDataException("Read model origin is not an actual committed source");
        }
        public PrivateSnapshotObservationResult Result()
        {
            var evaluations = inputs.Keys.Order(StringComparer.Ordinal).Select(id => new PrivateSnapshotEvaluationObservation(id,
                snapshots.GetValueOrDefault(id)?.SnapshotHash, EsDailySnapshotWire.Hash(inputs[id], limits), snapshots.GetValueOrDefault(id), operators.Values.Where(r => r.Identity.EvaluationId == id).OrderBy(r => r.Operator).ToArray(),
                finalized.GetValueOrDefault(id), projectedSnapshots.Contains(id), operators.Values.Count(r => r.Identity.EvaluationId == id && projectedOperators.Contains(r.DecisionId)),
                projectedFinals.Contains(id), recording.GetValueOrDefault(id))).ToArray();
            var result = new PrivateSnapshotObservationResult(1, expected.CaseId,
                hasUnknown || hasFinancial ? "Rejected" : allTables && sourceComplete && projectionComplete ? "Complete" : "Partial",
                database, owner, marker, true, "RepeatableRead", allTables, sourceComplete, projectionComplete,
                allTables && !hasFinancial && !hasUnknown, hasFinancial, hasUnknown,
                Hash(JsonSerializer.SerializeToUtf8Bytes(new { Scope = "AllObservedPrivateDatabaseFinancialOrUnclassifiedState.v1", Parts = financial.ToArray() })),
                schemaHash, sequencesHash, inputs.Count, totalRows, bytes, tables.ToArray(), sources.OrderBy(s => s.Stream, StringComparer.Ordinal).ThenBy(s => s.Revision).ToArray(), evaluations, diagnostics.ToArray(), "");
            return result with { EvidenceSha256 = Hash(JsonSerializer.SerializeToUtf8Bytes(result, Json)) };
        }
    }
    static bool ObservedDataFailure(Exception error) => error is InvalidDataException or JsonException or FormatException
        or KeyNotFoundException or ArgumentException or InvalidOperationException or OverflowException or MessagePack.MessagePackSerializationException or NullReferenceException;
    static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    static string Text(JsonElement value, string key) => value.GetProperty(key).GetString() ?? throw new InvalidDataException("Required observed text absent");
    static string? NullableText(JsonElement value, string key) => value.GetProperty(key).ValueKind == JsonValueKind.Null ? null : value.GetProperty(key).GetString();
    static long Long(JsonElement value, string key) => value.GetProperty(key).GetInt64();
    static byte[] Bytea(JsonElement value, string key) { var text = Text(value, key); return text.StartsWith("\\x", StringComparison.Ordinal) ? Convert.FromHexString(text[2..]) : throw new InvalidDataException("Observed bytea format unsupported"); }
    static Type? FindType(string name) => AuditTypes.SingleOrDefault(t => name == t.Name || name == t.FullName || name == t.AssemblyQualifiedName);
    static EsDailyAuditEvent Decode(Type type, long version, byte[] bytes) => type == typeof(EsDailyStrategySignalDecisionRecordedEvent) ? EventLogMessagePackCodec.Shared.Deserialize<EsDailyStrategySignalDecisionRecordedEvent>(version, bytes)
        : type == typeof(EsDailyStrategyPipelineDecisionRecordedEvent) ? EventLogMessagePackCodec.Shared.Deserialize<EsDailyStrategyPipelineDecisionRecordedEvent>(version, bytes)
        : type == typeof(EsDailyStrategyEvaluationFinalizedEvent) ? EventLogMessagePackCodec.Shared.Deserialize<EsDailyStrategyEvaluationFinalizedEvent>(version, bytes)
        : type == typeof(EsDailyStrategyEvaluationIncidentRecordedEvent) ? EventLogMessagePackCodec.Shared.Deserialize<EsDailyStrategyEvaluationIncidentRecordedEvent>(version, bytes)
        : EventLogMessagePackCodec.Shared.Deserialize<EsDailyStrategySelectionGroupResolvedEvent>(version, bytes);
}
