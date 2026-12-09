using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb;
using TomasAI.IFM.Framework.Storage.SchemaDb;
using TomasAI.IFM.Framework.Storage;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.Conventions;

public sealed class AllDbContextConventionTests
{
    [Fact]
    public void Storage_root_contains_only_the_factory_resolver_contracts_and_project_file()
    {
        var root = Path.Combine(DbContextConventionSource.RepositoryRoot, "TomasAI.IFM.Application.Storage");
        var files = Directory.GetFiles(root).Select(path => Path.GetFileName(path)).ToArray();
        Assert.Empty(StorageConventionAudit.InspectRootFiles(files));
        Assert.Equal(StorageConventionAudit.RootFiles.Order(StringComparer.Ordinal), files.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "DbContextFactory", "DbContextResolver", "IDbContextFactory", "IDbContextResolver" },
            Directory.GetFiles(root, "*.cs").SelectMany(path => StorageSource.Parse(path, File.ReadAllText(path)).Root
                .DescendantNodes().OfType<BaseTypeDeclarationSyntax>()).Select(type => type.Identifier.ValueText).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(typeof(DbContextFactory).Assembly.GetTypes(), type => type.Name is "PooledPostgresPayload" or "ApplicationStorageConnections");
        Assert.Equal(typeof(ObjectDataRepository<>).Assembly, typeof(TomasAI.IFM.Framework.Storage.Postgres.PooledPostgresPayload).Assembly);
        Assert.NotEqual(typeof(DbContextFactory).Assembly, typeof(TomasAI.IFM.Application.Storage.Composition.ApplicationStorageConnections).Assembly);
    }

    [Theory]
    [InlineData("ApplicationStorageConnections.cs")]
    [InlineData("PooledPostgresPayload.cs")]
    [InlineData("StorageDiagnosticLog.cs")]
    [InlineData("AnotherSharedHelper.cs")]
    [InlineData("README.md")]
    [InlineData("settings.json")]
    public void Root_layout_rejects_shared_helpers_and_unowned_non_source_files(string misplaced)
    {
        Assert.Empty(StorageConventionAudit.InspectRootFiles(StorageConventionAudit.RootFiles));
        var issue = Assert.Single(StorageConventionAudit.InspectRootFiles([.. StorageConventionAudit.RootFiles, misplaced]));
        Assert.Contains(misplaced, issue, StringComparison.Ordinal);
    }

    public static IEnumerable<object[]> Cases => StorageConventionAudit.Contexts.SelectMany(context => StorageConventionAudit.Rules.Select(rule => new object[] { context.Name, rule }));

    [Fact]
    public void Schema_sql_format_checks_catalog_shape_literals_comments_and_field_layout()
    {
        const string valid = """"
            public static class ExampleSchemaSql
            {
                /// <summary>Creates the sample table.</summary>
                internal const string CreateSample =
                    """
                    CREATE TABLE sample (
                        id bigint PRIMARY KEY,
                        label text DEFAULT 'a,b',
                        CHECK (id IN (1,2))
                    );
                    """;
            }
            """";
        var normalized = valid.ReplaceLineEndings("\n");
        static IReadOnlyList<string> Check(string source)
            => StorageConventionAudit.InspectSchemaSqlFormat(StorageSource.Parse("ExampleSchemaSql.cs", source));

        Assert.Empty(Check(normalized));
        const string second = """"
                /// <summary>Drops the sample table.</summary>
                internal const string DropSample =
                    """
                    DROP TABLE sample;
                    """;
            """";
        var next = second.ReplaceLineEndings("\n");
        Assert.Empty(Check(normalized.Insert(normalized.LastIndexOf('}'), next + "\n")));
        Assert.Contains(Check(normalized.Insert(normalized.IndexOf("    ///", StringComparison.Ordinal), next + "\n")),
            finding => finding.Contains("alphabetically", StringComparison.Ordinal));
        Assert.Contains(Check(normalized + "\ninternal sealed record Extra;"), finding => finding.Contains("exactly one", StringComparison.Ordinal));
        Assert.Contains(Check(normalized.Replace("public static class ExampleSchemaSql", "internal static class ExampleSchemaSql", StringComparison.Ordinal)),
            finding => finding.Contains("exactly one", StringComparison.Ordinal));
        Assert.Contains(Check(normalized.Replace("internal const string CreateSample", "public const string CreateSample", StringComparison.Ordinal)),
            finding => finding.Contains("internal const string", StringComparison.Ordinal));
        Assert.Contains(Check(normalized.Replace("    /// <summary>Creates the sample table.</summary>", "    // Creates the sample table.", StringComparison.Ordinal)),
            finding => finding.Contains("XML summary", StringComparison.Ordinal));
        Assert.Contains(Check(normalized.Replace("CreateSample =\n        ", "CreateSample = ", StringComparison.Ordinal)),
            finding => finding.Contains("opening triple quotes", StringComparison.Ordinal));
        Assert.Contains(Check(normalized.Replace(");", ")", StringComparison.Ordinal)), finding => finding.Contains("end with a semicolon", StringComparison.Ordinal));
        Assert.Contains(Check(normalized.Replace("id bigint PRIMARY KEY,\n            label", "id bigint PRIMARY KEY, label", StringComparison.Ordinal)),
            finding => finding.Contains("each field or constraint", StringComparison.Ordinal));
        Assert.Contains(Check(normalized.Replace("CHECK (id IN (1,2))", "CHECK (id IN (1,2)),", StringComparison.Ordinal)),
            finding => finding.Contains("each field or constraint", StringComparison.Ordinal));
        Assert.Contains(Check(normalized.Replace("    internal const", "    internal static class Nested { }\n    internal const", StringComparison.Ordinal)),
            finding => finding.Contains("internal const string", StringComparison.Ordinal));
    }

    [Fact]
    public void Runtime_sql_format_checks_catalog_members_case_and_quoted_values()
    {
        const string valid = """"
            public static class ExampleDbSql
            {
                /// <summary>Reads the sample value.</summary>
                internal const string ReadSample =
                    """
                    SELECT payload ->> 'MixedCaseKey'
                    FROM {0}
                    WHERE id = $1
                    ORDER BY label COLLATE "C";
                    """;
            }
            """";
        static IReadOnlyList<string> Check(string source) =>
            StorageConventionAudit.InspectRuntimeSqlFormat(StorageSource.Parse("ExampleDbSql.cs", source));

        Assert.Empty(Check(valid));
        const string transaction = """"
            public static class ExampleDbSql
            {
                /// <summary>Enforces readonly observer mode.</summary>
                internal const string ReadSnapshot =
                    """
                    SET TRANSACTION READ ONLY;
                    """;
            }
            """";
        Assert.Empty(Check(transaction));
        Assert.Empty(Check(valid.Replace("WHERE id = $1", "WHERE id = :bindMarker", StringComparison.Ordinal)));
        Assert.Contains(Check(valid.Replace("COLLATE \"C\";", "COLLATE \"C\"", StringComparison.Ordinal)),
            finding => finding.Contains("end with a semicolon", StringComparison.Ordinal));
        Assert.Contains(Check(valid.Replace("SELECT payload", "select payload", StringComparison.Ordinal)),
            finding => finding.Contains("uppercase SQL keywords", StringComparison.Ordinal));
        Assert.Contains(Check(valid.Replace("SELECT payload", "SELECT Payload", StringComparison.Ordinal)),
            finding => finding.Contains("lowercase unquoted identifiers", StringComparison.Ordinal));
        foreach (var member in new[] {
            "internal static string Read() => string.Empty;",
            "internal static string Text => string.Empty;",
            "internal static class Nested { }",
            "internal const int PageSize = 1;"
        })
            Assert.Contains(Check(valid.Insert(valid.LastIndexOf('}'), member + "\n")),
                finding => finding.Contains("internal const string", StringComparison.Ordinal));
        Assert.Contains(Check(valid.Replace("/// <summary>Reads the sample value.</summary>", "// Reads the sample.", StringComparison.Ordinal)),
            finding => finding.Contains("XML summary", StringComparison.Ordinal));
    }

    [Fact]
    public void Completed_catalog_statement_cannot_be_extended_with_another_clause()
    {
        var spec = new StorageContextSpec("ExampleDb", "ExampleDbContext");
        var source = StorageSource.Parse(spec.Extensions, """
            static class ExampleDbContextExtensions
            {
                static string Read() => ExampleDbSql.ReadSample + " ORDER BY label;";
            }
            """);

        Assert.Contains("instead of appending SQL", Assert.Single(StorageConventionAudit.Inspect(spec, "Statements", [source])), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("FeatureStorage")]
    [InlineData("ParameterProjectionMapping")]
    [InlineData("ParameterValueMapping")]
    [InlineData("ParameterWriteLease")]
    [InlineData("ConfigurationDbSession")]
    public void Context_support_types_must_be_declared_beside_the_extensions(string type)
    {
        var source = $$"""
            namespace Storage;
            internal sealed class {{type}} { }
            """;
        var standalone = StorageSource.Parse(type + ".cs", source);

        foreach (var spec in StorageConventionAudit.Contexts)
        {
            var colocated = StorageSource.Parse(spec.Extensions, source);
            Assert.Contains(type, Assert.Single(StorageConventionAudit.Inspect(spec, "Helpers", [standalone])), StringComparison.Ordinal);
            Assert.Empty(StorageConventionAudit.Inspect(spec, "Helpers", [colocated]));
        }
    }

    [Fact]
    public void Layout_reports_all_missing_extra_and_legacy_paths()
    {
        var spec = StorageConventionAudit.Contexts.Single(context => context.Name == "EventSourceDb");
        string[] valid =
        [
            "EventSourceActorDbContext.cs", "EventSourceActorDbContextExtensions.cs", "EventSourceActorDbParameters.cs",
            "EventSourceActorDbSql.cs", "IEventSourceActorDbContext.cs", "IEventSourceActorDbReadContext.cs",
            "IEventSourceActorDbWriteContext.cs", "Schema\\EventSourceActorSchemaDb.cs", "Schema/EventSourceActorSchemaSql.cs"
        ];
        Assert.Empty(StorageConventionAudit.InspectLayout(spec, valid, ["Schema"]));
        var findings = StorageConventionAudit.InspectLayout(spec,
            [.. valid.Where(path => path != "EventSourceActorDbSql.cs"), "EventSourceDbSql.cs", "IExtraWriteContext.cs", "Schema/Nested/notes.md"],
            ["Schema", "Schema\\Nested", "Empty"]);
        Assert.Equal(6, findings.Count);
        Assert.Contains(findings, finding => finding.EndsWith("missing file EventSourceActorDbSql.cs", StringComparison.Ordinal));
        Assert.Contains(findings, finding => finding.EndsWith("unexpected directory Schema/Nested", StringComparison.Ordinal));
    }

    [Fact]
    public void Catalog_placement_and_dialect_are_checked_independently()
    {
        var postgres = StorageConventionAudit.Contexts.Single(context => context.Name == "EventSourceDb");
        var scylla = StorageConventionAudit.Contexts.Single(context => context.Name == "TradeTickQuoteDb");
        var misplaced = StorageSource.Parse(postgres.Extensions, """class Example { const string Query = "SELECT id FROM example;"; }""");
        var cql = StorageSource.Parse(postgres.RuntimeCatalog, """class Example { const string Query = "SELECT id FROM example ALLOW FILTERING;"; }""");
        var sql = StorageSource.Parse(scylla.RuntimeCatalog, """class Example { const string Query = "SELECT id FROM example WHERE id=$1;"; }""");
        var adapter = StorageSource.Parse(postgres.Parameters, "interface IExtraTransaction {}");
        var contract = StorageSource.Parse(postgres.Write + ".cs", "interface IExtraTransaction {}");
        var misplacedHelper = StorageSource.Parse(postgres.RuntimeCatalog, "internal sealed class TransactionAdapter {}");

        Assert.Single(StorageConventionAudit.Inspect(postgres, "Statements", [misplaced]));
        Assert.Empty(StorageConventionAudit.Inspect(postgres, "Statements", [cql]));
        Assert.Single(StorageConventionAudit.Inspect(postgres, "Dialect", [cql]));
        Assert.Single(StorageConventionAudit.Inspect(scylla, "Dialect", [sql]));
        Assert.Single(StorageConventionAudit.Inspect(postgres, "Helpers", [adapter]));
        Assert.Single(StorageConventionAudit.Inspect(postgres, "Helpers", [misplacedHelper]));
        Assert.Empty(StorageConventionAudit.Inspect(postgres, "Helpers", [contract]));
    }

    [Fact]
    public void Event_source_audit_reports_misplaced_helpers_sql_replay_mappers_and_risk_replay()
    {
        var source = StorageSource.Parse("Journal.cs", """
            namespace Storage;
            internal sealed class AtomicPreparationLane { }
            internal sealed class Journal
            {
                const string Query = Columns + "WHERE el.eventStreamId=$1 ORDER BY el.eventVersion;";
                const string Join = Columns + "JOIN projection_receipt r ON r.event_id=el.eventVersion;";
                void Replay()
                {
                    object Read(IObjectDataRecord record) => record.GetLong(0);
                    RiskCompletionProjection.WriteAsync(transaction, completed, token);
                }
            }
            """);
        var spec = StorageConventionAudit.Contexts.Single(context => context.Name == "EventSourceDb");

        Assert.Equal(2, StorageConventionAudit.Inspect(spec, "Helpers", [source]).Count);
        Assert.Equal(2, StorageConventionAudit.Inspect(spec, "Statements", [source]).Count);
        Assert.Single(StorageConventionAudit.Inspect(spec, "Mappers", [source]));
        Assert.Single(StorageConventionAudit.Inspect(spec, "Ownership", [source]));
    }

    [Fact]
    public void Named_mapper_forwarding_and_map_reduce_reducers_are_not_inline_record_mappers()
    {
        var source = StorageSource.Parse("ExampleDbContext.cs", """
            class ExampleDbContext {
                void Read() {
                    query.ExecuteQueryAsync(row => MapToResult(row, contract));
                    query.ExecuteMapReduceAsync(MapToResult, rows => total += rows.Count());
                    query.ExecuteQueryAsync(row => new Result(row.GetInt(0)));
                    query.ExecuteQueryAsync(row => MapToResult(row.GetInt(0), contract));
                }
            }
            """);
        Assert.Equal(2, StorageConventionAudit.Inspect(
            new("ExampleDb", "ExampleDbContext"), "Mappers", [source]).Count);
    }

    [Fact]
    public void Inventory_covers_every_concrete_runtime_repository_regardless_of_filename()
    {
        var actual = typeof(DbContextFactory).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && !typeof(IDbSchemaContext).IsAssignableFrom(type)
                // This helper is bound to a transaction owned by MarketDataServiceDbContext.
                && type != typeof(MarketDataServiceTransactionRepository)
                && DerivesFromObjectDataRepository(type))
            .Select(type => type.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(StorageConventionAudit.Contexts.Select(context => context.Context).Order(StringComparer.Ordinal), actual);
        Assert.Equal(14, actual.Length);
    }

    private static bool DerivesFromObjectDataRepository(Type type)
    {
        for (var baseType = type.BaseType; baseType is not null; baseType = baseType.BaseType)
            if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(ObjectDataRepository<>))
                return true;
        return false;
    }

    [Fact]
    public void Complete_report_retains_every_context_rule_and_individual_finding()
    {
        var report = StorageConventionAudit.Contexts.Select(spec => new
        {
            Context = spec.Name,
            Checks = StorageConventionAudit.Rules.Select(rule => new { Rule = rule, Findings = StorageConventionAudit.Inspect(spec, rule) }).ToArray()
        }).ToArray();
        Assert.Equal(14, report.Length);
        Assert.Equal(Cases.Count(), report.Sum(entry => entry.Checks.Length));
        if (Environment.GetEnvironmentVariable("IFM_STORAGE_CONVENTION_REPORT") is { Length: > 0 } path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
    }

    [Fact]
    public void Domain_ownership_cannot_be_hidden_elsewhere_in_the_Storage_project()
    {
        var root = Path.Combine(DbContextConventionSource.RepositoryRoot, "TomasAI.IFM.Application.Storage");
        var sources = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"))
            .Select(path => StorageSource.Parse(path, File.ReadAllText(path))).ToArray();
        var issues = StorageConventionAudit.Inspect(new("StorageBoundary", "StorageBoundaryDbContext"), "Ownership", sources);
        Assert.True(issues.Count == 0, string.Join("\n", issues));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_context_and_supporting_folder_follows_each_convention(string context, string rule)
    {
        var spec = StorageConventionAudit.Contexts.Single(spec => spec.Name == context);
        var findings = StorageConventionAudit.Inspect(spec, rule);
        Assert.True(findings.Count == 0, $"{context}/{rule}: {findings.Count} finding(s).\n" + string.Join("\n", findings));
    }

    [Theory]
    [InlineData("Helpers")]
    [InlineData("Mappers")]
    [InlineData("Statements")]
    [InlineData("FluentCalls")]
    [InlineData("Documentation")]
    public void Shared_schema_infrastructure_follows_the_same_implementation_boundaries(string rule)
    {
        var root = Path.Combine(DbContextConventionSource.RepositoryRoot, "TomasAI.IFM.Framework.Storage", "SchemaDb");
        var sources = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(path => StorageSource.Parse(path, File.ReadAllText(path))).ToArray();
        var issues = StorageConventionAudit.Inspect(new("SchemaDb", "SchemaDbContext"), rule, sources);
        Assert.True(issues.Count == 0, string.Join("\n", issues));
    }

    [Fact]
    public void Shared_schema_infrastructure_is_owned_by_Framework_and_Storage_has_only_concrete_database_folders()
    {
        var storage = Path.Combine(DbContextConventionSource.RepositoryRoot, "TomasAI.IFM.Application.Storage");
        Assert.Equal(StorageConventionAudit.Contexts.Select(context => context.Name).Order(StringComparer.Ordinal),
            Directory.GetDirectories(storage).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var framework = typeof(ObjectDataRepository<>).Assembly;
        Assert.Equal(framework, typeof(SchemaObjectDefinition).Assembly);
        Assert.Equal(framework, typeof(IDbSchemaContext).Assembly);
        Assert.Equal(framework, typeof(SchemaDbContext<>).Assembly);
        Assert.DoesNotContain(framework.GetReferencedAssemblies(), name => name.Name!.StartsWith("TomasAI.IFM.Application.", StringComparison.Ordinal));
        Assert.DoesNotContain(typeof(DbContextFactory).Assembly.GetTypes(), type => type.Namespace == typeof(SchemaObjectDefinition).Namespace);
    }

    [Fact]
    public void Auditor_reports_all_helper_validation_and_event_creation_occurrences()
    {
        var spec = new StorageContextSpec("ExampleDb", "ExampleDbContext");
        var source = StorageSource.Parse("ExampleDbContextExtensions.cs", """
            class ExampleDbContextExtensions {
              void ValidateRequiredArgument(object first) { ArgumentNullException.ThrowIfNull(first); }
              void Store(object second) { ValidateRequiredArgument(second); ArgumentException.ThrowIfNullOrWhiteSpace(second); }
              void HiddenPolicy() { var first = new FirstCreatedEvent(); var second = new SecondCreatedEvent(); }
            }
            """);
        Assert.Equal(3, StorageConventionAudit.Inspect(spec, "Validation", [source]).Count);
        Assert.Equal(2, StorageConventionAudit.Inspect(spec, "Ownership", [source]).Count);
    }

    [Fact]
    public void Auditor_flags_typed_application_cache_policy_even_in_supporting_files()
    {
        var source = StorageSource.Parse("ImmutableRows.cs", """
            class ImmutableRows {
              readonly AsyncReadCache<string, Row> exactVersions = new(512, TimeSpan.FromHours(1));
            }
            """);
        var finding = Assert.Single(StorageConventionAudit.Inspect(
            new("ExampleDb", "ExampleDbContext"), "Ownership", [source]));
        Assert.Contains("cache policy", finding, StringComparison.Ordinal);
    }

    [Fact]
    public void Auditor_preserves_constructor_and_database_resource_integrity_guards()
    {
        var spec = new StorageContextSpec("ExampleDb", "ExampleDbContext");
        var source = StorageSource.Parse("ExampleDbContext.cs", """
            class ExampleDbContext {
              ExampleDbContext(object connection) { ArgumentNullException.ThrowIfNull(connection); }
              void Write(object transaction) { ArgumentNullException.ThrowIfNull(transaction); }
              void WriteEnlisted(IEnlistedPostgresTransaction enlisted) { ArgumentNullException.ThrowIfNull(enlisted); }
              void WriteQualified(EventSourceDb.IEnlistedPostgresTransaction enlisted) { ArgumentNullException.ThrowIfNull(enlisted); }
              void WriteRequest(WriteRequestDto enlisted) { ArgumentNullException.ThrowIfNull(enlisted); }
              static object MapToRow(object row) { ArgumentNullException.ThrowIfNull(row); return row; }
            }
            static class ExampleDbContextExtensions {
              extension(IEnlistedPostgresTransaction db) {
                void Write() { ArgumentNullException.ThrowIfNull(db); }
              }
            }
            """);
        var finding = Assert.Single(StorageConventionAudit.Inspect(spec, "Validation", [source]));
        Assert.Contains("Incoming validation", finding, StringComparison.Ordinal);
    }

    [Fact]
    public void Trade_cursor_decoder_retains_storage_fences_and_flags_the_request_bounds()
    {
        var source = StorageSource.Parse("TradeDbContextExtensions.cs", """
            static class TradeDbContextExtensions {
              extension(IEnlistedPostgresTransaction db) {
                void TradeReadPositionHistoryAsync(int pageSize, byte[]? cursor) {
                  if (pageSize < 1) throw new ArgumentException("Invalid request", nameof(pageSize));
                  if (cursor is not null) {
                    var last = JsonSerializer.Deserialize<TradeReadPositionCursor>(cursor);
                    if (last is null) throw new ArgumentException("Invalid cursor", nameof(cursor));
                  }
                }
              }
            }
            """);
        Assert.Single(StorageConventionAudit.Inspect(
            new("TradeDb", "TradeDbContext"), "Validation", [source]));
    }

    [Fact]
    public void Projector_request_helpers_are_flagged_but_the_enlisted_executor_keeps_binding_guards()
    {
        var spec = new StorageContextSpec("ExampleDb", "ExampleDbContext");
        var source = StorageSource.Parse("ExampleDbContext.cs", """
            class EnlistedEventTransaction {
              void ExecuteAsync(object[] parameters) { ArgumentNullException.ThrowIfNull(parameters); }
            }
            class ExampleDbContext {
              void Write(object[] parameters, string name) {
                ArgumentNullException.ThrowIfNull(parameters);
                ValidateProjectorIdentity(1, name);
              }
            }
            """);
        Assert.Equal(2, StorageConventionAudit.Inspect(spec, "Validation", [source]).Count);
    }

    [Fact]
    public void Postgres_connection_and_executor_guards_do_not_exempt_caller_inputs()
    {
        var source = StorageSource.Parse("ExampleDbContext.cs", """
            record struct PostgresDatabaseIdentity {
              void Parse(string connectionString) { ArgumentException.ThrowIfNullOrWhiteSpace(connectionString); }
            }
            class PostgresEventTransaction {
              void ExecuteOnceAsync(object operation) { ArgumentNullException.ThrowIfNull(operation); }
              void WriteDraft(object operation) { ArgumentNullException.ThrowIfNull(operation); }
            }
            """);
        Assert.Single(StorageConventionAudit.Inspect(
            new("ExampleDb", "ExampleDbContext"), "Validation", [source]));
    }

    [Fact]
    public void Audit_flags_implicit_identity_allocation_outside_the_sequence_context()
    {
        var source = StorageSource.Parse("ExampleDbContext.cs", """
            class ExampleDbContext {
              void Write() { var id = sequence.GetSequenceIdAsync(name); }
              void Read() { var id = sequence.GetCurrentSequenceIdAsync(name); }
            }
            """);
        var finding = Assert.Single(StorageConventionAudit.Inspect(
            new("ExampleDb", "ExampleDbContext"), "Ownership", [source]));
        Assert.Contains("Allocate application identities", finding, StringComparison.Ordinal);
        Assert.Empty(StorageConventionAudit.Inspect(
            new("SequenceIdDb", "ExampleDbContext"), "Ownership", [source]));
    }

    [Fact]
    public void Auditor_rejects_inline_result_mappers_in_supporting_files()
    {
        var source = StorageSource.Parse("ExampleDbContextExtensions.cs", """
            static class ExampleDbContextExtensions {
              void Read() { db.ExecuteSingleAsync(row => row.GetString(0)); db.QueryAsync(sql, values, static row => row.GetLong(1), token); }
              static long MapToValue(IObjectDataRecord row) => row.GetLong(0);
            }
            """);
        Assert.Equal(2, StorageConventionAudit.Inspect(new("ExampleDb", "ExampleDbContext"), "Mappers", [source]).Count);
    }

    [Fact]
    public void Auditor_requires_documented_primary_constructor_arguments()
    {
        var source = StorageSource.Parse("ExampleDbContext.cs", """
            /// <summary>Persists accepted values.</summary>
            /// <param name="connection"></param>
            class ExampleDbContext(object connection) {}
            """);
        var findings = StorageConventionAudit.Inspect(new("ExampleDb", "ExampleDbContext"), "Documentation", [source]);
        Assert.Contains(findings, finding => finding.Contains("primary-constructor parameter documentation: connection", StringComparison.Ordinal));
    }

    [Fact]
    public void Auditor_recognizes_valid_CSharp14_blocks_and_rejects_ordinary_helpers()
    {
        var spec = new StorageContextSpec("ExampleDb", "ExampleDbContext");
        var source = StorageSource.Parse("ExampleDbContextExtensions.cs", """
            static class ExampleDbContextExtensions {
              extension(ExampleDbContext context) { void Bind() {} }
              static void OrdinaryHelper() {}
            }
            """);
        Assert.DoesNotContain(source.Root.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var issue = Assert.Single(StorageConventionAudit.Inspect(spec, "Helpers", [source]));
        Assert.Contains("ordinary static/legacy", issue, StringComparison.Ordinal);
    }
}
