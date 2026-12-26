using System.Text.Json;
using NATS.Client.Core;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;

namespace Ifm.SnapshotNormalQualification;

/// <summary>Closed private resource binding; no credential appears in logged URLs or portable data.</summary>
public sealed class NormalAuditPrivateBindings
{
    readonly string natsPassword;
    readonly string observerConnection;
    readonly IDbConnectionSettings settings;
    public RuntimeBindingRequest Request { get; }
    public CaseResourceBackendReceipt Provisioning { get; }
    public string NormalEnvironment { get; }
    public SupervisionProfile Resources { get; }
    public NormalAuditOperationDiagnostics? Diagnostics { get; init; }
    internal IDbConnectionSettings Settings => settings;
    public string PostgresCredentialVariable => NormalEnvironment == "Development" ? "POSTGRES_DEV_KEY" : "POSTGRES_PROD_KEY";

    public NormalAuditPrivateBindings(RuntimeBindingRequest request, CaseResourceBackendReceipt provisioning,
        SupervisionProfile resources, string normalEnvironment, Func<string, string?> privateEnvironment)
    {
        ArgumentNullException.ThrowIfNull(privateEnvironment);
        resources.Validate();
        var target = request.Validate(); var claim = provisioning.Claim;
        if (normalEnvironment is not ("Development" or "Production")
            || privateEnvironment("DOTNET_ENVIRONMENT") != normalEnvironment
            || privateEnvironment("ASPNETCORE_ENVIRONMENT") != normalEnvironment)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.EXPLICIT_NORMAL_CREDENTIAL_ENVIRONMENT");
        if (request.PostgresHost != "127.0.0.1" || request.PostgresPort != 15432 || request.NatsUrl != "nats://127.0.0.1:14222"
            || provisioning.Version != 2 || claim.Version != 2 || request.RunId != claim.RunId || request.Generation != claim.Generation
            || request.RequestSha256 != claim.SubmittedRequestSha256 || request.InfrastructureInstance != claim.InfrastructureInstance
            || target.NamespaceKey != claim.NamespaceKey || target.PostgresDatabase != claim.PostgresDatabase
            || target.RuntimePrincipal != claim.RuntimePrincipal || target.NatsAccount != claim.NatsAccount
            || target.MutableDirectory != claim.MutableDirectory || provisioning.PostgresDatabase != target.PostgresDatabase
            || provisioning.RuntimePrincipal != target.RuntimePrincipal || provisioning.NatsAccount != target.NatsAccount
            || provisioning.NatsProcessIdentity is not { ProcessId: > 0, StartedUtcTicks: > 0 } nats
            || string.IsNullOrWhiteSpace(nats.ServerId))
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.OWNED_RESOURCE_BINDINGS");
        NormalEnvironment = normalEnvironment; Request = request; Provisioning = provisioning; Resources = resources;
        string Password(string variable)
        {
            var raw = privateEnvironment(variable);
            if (raw is null || raw.Length > 4096) throw new InvalidDataException("NORMAL.AUDIT_PROBE.PRIVATE_CREDENTIAL_REQUIRED");
            using var data = JsonDocument.Parse(raw);
            var fields = data.RootElement.EnumerateObject().ToArray();
            if (fields.Length != 2 || fields.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != 2
                || data.RootElement.GetProperty("userid").GetString() != target.RuntimePrincipal)
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.PRIVATE_PRINCIPAL_MISMATCH");
            var secret = data.RootElement.GetProperty("password").GetString();
            if (secret is not { Length: 64 } || !secret.All(char.IsAsciiHexDigitLower))
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.PRIVATE_SECRET_SHAPE");
            return secret;
        }
        var postgresPassword = Password(PostgresCredentialVariable);
        natsPassword = Password("NATS_NORMAL_AUDIT_KEY");
        if (postgresPassword == natsPassword) throw new InvalidDataException("NORMAL.AUDIT_PROBE.DISTINCT_CREDENTIAL_ROLES");
        var dsn = new NpgsqlConnectionStringBuilder
        {
            Host = request.PostgresHost, Port = request.PostgresPort, Database = target.PostgresDatabase,
            Pooling = true, MinPoolSize = 0, MaxPoolSize = resources.DatabaseConnections,
            Timeout = Math.Min(resources.IoSeconds, 30), CommandTimeout = resources.IoSeconds,
            ApplicationName = "IFM.NormalAudit." + request.RunId.ToString("N")
        };
        // Existing normal domain SQL/settings; no imaginary unused Scylla destination.
        settings = new ReadonlySettings(ApplicationStorageConnections.CreatePostgres(dsn.ConnectionString));
        var observer = new NpgsqlConnectionStringBuilder(dsn.ConnectionString)
            { Username = target.RuntimePrincipal, Password = postgresPassword, Pooling = false };
        observerConnection = observer.ConnectionString;
    }

    internal NatsConnectionManager CreateConnectionManager() => new(NatsRequestReplyMode.SharedInbox,
        new NatsAuthOpts { Username = Provisioning.RuntimePrincipal, Password = natsPassword });
    internal PostgresEventTransaction CreateTransactions(SupervisionProfile resources) => new(settings,
        defaultQueryTimeout: new PostgresQueryTimeout(TimeSpan.FromSeconds(resources.IoSeconds)));
    internal Task<Ifm.SnapshotControllerProbe.PrivateSnapshotObservationResult> ObserveAsync(
        TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailySnapshotCase expected,
        TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyCanonicalLimits limits,
        CancellationToken token) => Ifm.SnapshotControllerProbe.PrivateSnapshotObservation.InspectAsync(observerConnection,
            expected, limits, new(10000, 100000, 67108864, TimeSpan.FromSeconds(Resources.IoSeconds)), token);
    public async Task<SnapshotBoundPostgres> VerifyOwnedPostgresAsync(AttemptSupervisor owner, CancellationToken token)
    {
        owner.RequireAdmission();
        if (owner.Identity.RunId != Request.RunId || owner.Identity.Generation != Request.Generation
            || owner.Identity.SubmittedRequestSha256 != Request.RequestSha256 || owner.Profile.Sha256 != Resources.Sha256)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.POSTGRES_OWNER_ASSOCIATION");
        var bound = new SnapshotBoundPostgres(Diagnostics is{} diagnostics?new NormalAuditDiagnosticPostgres(CreateTransactions(Resources),diagnostics):CreateTransactions(Resources), owner, Request);
        await bound.VerifyAsync(token);
        return bound;
    }
    public override string ToString() => "Owned normal audit resources (credentials redacted)";
    sealed class ReadonlySettings(IDbConnectionSettings source) : IDbConnectionSettings
    {
        public IDbConnectionSetting this[string name] => source[name];
        public int Count => source.Count;
        public IDbConnectionSettings Add(string name, string connectionString, string providerName)
            => throw new InvalidOperationException("NORMAL.AUDIT_PROBE.IMMUTABLE_SETTINGS");
    }
}
