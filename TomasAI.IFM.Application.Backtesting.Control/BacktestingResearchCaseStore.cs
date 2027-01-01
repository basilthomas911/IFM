using MessagePack;
using MessagePack.Resolvers;
using Npgsql;
using NpgsqlTypes;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Reusable research-derived case authoring. References prepared inputs; contains no broker credentials or Run authority.</summary>
public sealed record BacktestingResearchCaseDefinition(string CaseId, long Revision, string Name,
    Guid PreparedProfileId, long PreparedRevision, string SessionDate, string Strategy, string ExpectedOutcome,
    string WindowStartEt, string WindowEndEt, string CostProfile, string SlippageTreatment,
    decimal FeePerContractSideUsd, int SlippageTicksPerSide, decimal TickSize, decimal PointValue,
    decimal InitialCapitalUsd, int Contracts, string ResearchSourceId, string ResearchSourceSha256,
    byte[] OracleMessagePack, byte[] FinancialAuthoringMessagePack);

/// <summary>Comparison evidence is read-only reporting, never a substitute for the financial owner's saved receipts.</summary>
public sealed record BacktestingResearchCaseComparison(string CaseId, long CaseRevision, Guid RunId,
    long Generation, string Strategy, string ObservedOutcome, decimal ResearchGrossUsd, decimal ResearchFeesUsd,
    decimal ResearchSlippageUsd, decimal ResearchNetUsd, decimal ApplicationGrossUsd, decimal ApplicationFeesUsd,
    decimal ApplicationSlippageUsd, decimal ApplicationNetUsd, byte[] EvidenceMessagePack);

/// <summary>Cold authoring/results only. Explicit schema installation; no preparation, strategy or financial commands.</summary>
public sealed class BacktestingResearchCaseStore(NpgsqlDataSource source)
{
    const int MaximumBytes = 4 * 1024 * 1024;
    static readonly MessagePackSerializerOptions Options = MessagePackSerializerOptions.Standard
        .WithResolver(ContractlessStandardResolver.Instance).WithSecurity(MessagePackSecurity.UntrustedData);

    void RequireDatabase() => BacktestingPreparedStoreSchema.RequireDedicatedDatabase(source);

    public async Task InstallAsync(CancellationToken token = default)
    {
        RequireDatabase();
        await using var connection = await source.OpenConnectionAsync(token).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("""
            CREATE SCHEMA IF NOT EXISTS backtesting_research;
            CREATE TABLE IF NOT EXISTS backtesting_research.application_case (
                case_id text NOT NULL CHECK(length(case_id) BETWEEN 1 AND 128),
                revision bigint NOT NULL CHECK(revision > 0),
                profile_id uuid NOT NULL, profile_revision bigint NOT NULL CHECK(profile_revision > 0),
                session_date date NOT NULL, strategy text NOT NULL, expected_outcome text NOT NULL,
                definition bytea NOT NULL CHECK(octet_length(definition) BETWEEN 1 AND 4194304),
                PRIMARY KEY(case_id, revision));
            CREATE TABLE IF NOT EXISTS backtesting_research.run_comparison (
                run_id uuid NOT NULL, generation bigint NOT NULL CHECK(generation > 0), strategy text NOT NULL,
                case_id text NOT NULL, case_revision bigint NOT NULL,
                comparison bytea NOT NULL CHECK(octet_length(comparison) BETWEEN 1 AND 4194304),
                PRIMARY KEY(run_id, generation, strategy),
                FOREIGN KEY(case_id, case_revision) REFERENCES backtesting_research.application_case(case_id, revision));
            """, connection);
        await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
    }

    public async Task SaveAsync(BacktestingResearchCaseDefinition value, CancellationToken token = default)
    {
        Validate(value); RequireDatabase(); var bytes = Encode(value);
        await using var connection = await source.OpenConnectionAsync(token).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("""
            WITH written AS (INSERT INTO backtesting_research.application_case
            (case_id,revision,profile_id,profile_revision,session_date,strategy,expected_outcome,definition)
            SELECT $1,$2,$3,$4,$5,$6,$7,$8
            WHERE EXISTS (SELECT 1 FROM backtesting_setup.backtesting_configuration WHERE profile_id=$3 AND saved_revision=$4)
            ON CONFLICT(case_id,revision) DO NOTHING RETURNING definition)
            SELECT definition FROM written
            UNION ALL SELECT definition FROM backtesting_research.application_case WHERE case_id=$1 AND revision=$2 LIMIT 1;
            """, connection);
        command.Parameters.AddWithValue(value.CaseId); command.Parameters.AddWithValue(value.Revision);
        command.Parameters.AddWithValue(value.PreparedProfileId); command.Parameters.AddWithValue(value.PreparedRevision);
        command.Parameters.AddWithValue(DateOnly.ParseExact(value.SessionDate, "yyyy-MM-dd"));
        command.Parameters.AddWithValue(value.Strategy); command.Parameters.AddWithValue(value.ExpectedOutcome);
        command.Parameters.AddWithValue(NpgsqlDbType.Bytea, bytes);
        var previous = await command.ExecuteScalarAsync(token).ConfigureAwait(false) as byte[];
        if (previous is null || !previous.AsSpan().SequenceEqual(bytes))
            throw new InvalidDataException("BACKTEST.RESEARCH_CASE.PROFILE_MISSING_OR_CONFLICT");
    }

    public async Task<BacktestingResearchCaseDefinition?> LoadAsync(string id, long revision, CancellationToken token = default)
    {
        RequireDatabase(); await using var connection = await source.OpenConnectionAsync(token).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT definition FROM backtesting_research.application_case WHERE case_id=$1 AND revision=$2", connection);
        command.Parameters.AddWithValue(id); command.Parameters.AddWithValue(revision);
        return await command.ExecuteScalarAsync(token).ConfigureAwait(false) is byte[] bytes ? Decode<BacktestingResearchCaseDefinition>(bytes) : null;
    }

    public async Task<BacktestingResearchCaseDefinition[]> ListAsync(CancellationToken token = default)
    {
        RequireDatabase(); var result = new List<BacktestingResearchCaseDefinition>();
        await using var connection = await source.OpenConnectionAsync(token).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT definition FROM backtesting_research.application_case ORDER BY case_id,revision LIMIT 1024", connection);
        await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false)) result.Add(Decode<BacktestingResearchCaseDefinition>((byte[])reader[0]));
        return result.ToArray();
    }

    public async Task SaveComparisonAsync(BacktestingResearchCaseComparison value, CancellationToken token = default)
    {
        var definition = await LoadAsync(value.CaseId, value.CaseRevision, token).ConfigureAwait(false)
            ?? throw new InvalidDataException("BACKTEST.RESEARCH_CASE.UNKNOWN_CASE");
        if (value.RunId == Guid.Empty || value.Generation < 1 || value.Strategy != definition.Strategy ||
            value.ObservedOutcome is not ("Profit" or "Loss" or "NoTrade") ||
            value.ResearchFeesUsd < 0 || value.ResearchSlippageUsd < 0 || value.ApplicationFeesUsd < 0 || value.ApplicationSlippageUsd < 0 ||
            value.ResearchNetUsd != value.ResearchGrossUsd - value.ResearchFeesUsd - value.ResearchSlippageUsd ||
            value.ApplicationNetUsd != value.ApplicationGrossUsd - value.ApplicationFeesUsd - value.ApplicationSlippageUsd ||
            value.ObservedOutcome == "Profit" && value.ApplicationNetUsd <= 0 ||
            value.ObservedOutcome == "Loss" && value.ApplicationNetUsd >= 0 ||
            value.ObservedOutcome == "NoTrade" && (value.ApplicationGrossUsd != 0 || value.ApplicationFeesUsd != 0 || value.ApplicationSlippageUsd != 0 || value.ApplicationNetUsd != 0) ||
            value.EvidenceMessagePack is not { Length: > 0 and <= MaximumBytes })
            throw new InvalidDataException("BACKTEST.RESEARCH_CASE.COMPARISON_INVALID");
        var bytes = Encode(value);
        await using var connection = await source.OpenConnectionAsync(token).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("""
            WITH written AS (INSERT INTO backtesting_research.run_comparison(run_id,generation,strategy,case_id,case_revision,comparison)
            SELECT $1,$2,$3,$4,$5,$6 WHERE EXISTS (
              SELECT 1 FROM backtesting_results.resident_result WHERE run_id=$1 AND generation=$2 AND prepared_profile_id=$7 AND configuration_revision=$8 AND session_date=$9)
            ON CONFLICT(run_id,generation,strategy) DO NOTHING RETURNING comparison)
            SELECT comparison FROM written
            UNION ALL SELECT comparison FROM backtesting_research.run_comparison WHERE run_id=$1 AND generation=$2 AND strategy=$3 LIMIT 1;
            """, connection);
        command.Parameters.AddWithValue(value.RunId); command.Parameters.AddWithValue(value.Generation);
        command.Parameters.AddWithValue(value.Strategy); command.Parameters.AddWithValue(value.CaseId);
        command.Parameters.AddWithValue(value.CaseRevision); command.Parameters.AddWithValue(NpgsqlDbType.Bytea, bytes);
        command.Parameters.AddWithValue(definition.PreparedProfileId);
        command.Parameters.AddWithValue(definition.PreparedRevision);
        command.Parameters.AddWithValue(DateOnly.ParseExact(definition.SessionDate, "yyyy-MM-dd"));
        var previous = await command.ExecuteScalarAsync(token).ConfigureAwait(false) as byte[];
        if (previous is null || !previous.AsSpan().SequenceEqual(bytes))
            throw new InvalidDataException("BACKTEST.RESEARCH_CASE.SAVED_RUN_MISSING_OR_CONFLICT");
    }

    public async Task<BacktestingResearchCaseComparison[]> ComparisonsAsync(string id, long revision, CancellationToken token = default)
    {
        RequireDatabase(); var result = new List<BacktestingResearchCaseComparison>();
        await using var connection = await source.OpenConnectionAsync(token).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT comparison FROM backtesting_research.run_comparison WHERE case_id=$1 AND case_revision=$2 ORDER BY run_id,generation LIMIT 1024", connection);
        command.Parameters.AddWithValue(id); command.Parameters.AddWithValue(revision);
        await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false)) result.Add(Decode<BacktestingResearchCaseComparison>((byte[])reader[0]));
        return result.ToArray();
    }

    static byte[] Encode<T>(T value)
    { var bytes = MessagePackSerializer.Serialize(value, Options); return bytes.Length is > 0 and <= MaximumBytes ? bytes : throw new InvalidDataException("BACKTEST.RESEARCH_CASE.SIZE_LIMIT"); }
    static T Decode<T>(byte[] bytes)
    { if (bytes.Length is < 1 or > MaximumBytes) throw new InvalidDataException("BACKTEST.RESEARCH_CASE.SIZE_LIMIT"); return MessagePackSerializer.Deserialize<T>(bytes, Options); }
    public static byte[] EncodeDocument<T>(T value) => Encode(value);
    public static T DecodeDocument<T>(byte[] bytes) => Decode<T>(bytes);
    static void Validate(BacktestingResearchCaseDefinition v)
    {
        if (string.IsNullOrWhiteSpace(v.CaseId) || v.CaseId.Length > 128 || !v.CaseId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') ||
            v.Revision < 1 || string.IsNullOrWhiteSpace(v.Name) || v.Name.Length > 256 || v.PreparedProfileId == Guid.Empty || v.PreparedRevision < 1 ||
            !DateOnly.TryParseExact(v.SessionDate, "yyyy-MM-dd", out var date) ||
            !BacktestingPreparedConfigurationValidation.Strategies.Contains(v.Strategy) || v.ExpectedOutcome is not ("Profit" or "Loss" or "NoTrade") ||
            !TimeOnly.TryParseExact(v.WindowStartEt, "HH:mm:ss", out var start) || !TimeOnly.TryParseExact(v.WindowEndEt, "HH:mm:ss", out var end) || end <= start ||
            v.CostProfile != "Research.IBKR.LegacyDateFees.OneTickPerSide.SeparateCost.v1" || v.SlippageTreatment != "SeparateCost" ||
            v.FeePerContractSideUsd != (date < new DateOnly(2026, 7, 1) ? 2.25m : 2.24m) || v.SlippageTicksPerSide != 1 ||
            v.TickSize != .25m || v.PointValue != 50m || v.InitialCapitalUsd <= 0 || v.Contracts != 1 ||
            string.IsNullOrWhiteSpace(v.ResearchSourceId) || v.ResearchSourceSha256 is not { Length: 64 } || !v.ResearchSourceSha256.All(char.IsAsciiHexDigitLower) ||
            v.OracleMessagePack is not { Length: > 0 and <= MaximumBytes } || v.FinancialAuthoringMessagePack is not { Length: > 0 and <= MaximumBytes })
            throw new InvalidDataException("BACKTEST.RESEARCH_CASE.DEFINITION_INVALID");
    }
}
