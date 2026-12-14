using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace TomasAI.IFM.IntegrationTesting;

/// <summary>
/// Owns isolated PostgreSQL and NATS/JetStream, optional ScyllaDB CQL and benchmark-only Redis
/// environment whose host ports and data namespaces are unique to one test run.
/// </summary>
public sealed class IsolatedIntegrationInfrastructure : IAsyncDisposable
{
    const string PostgresImage = "postgres:17.2";
    const string RedisImage = "redis:latest";
    const string NatsImage = "nats:2.12.0-alpine";
    const string CassandraImage = "cassandra:5.0";
    const string ScyllaImage = "scylladb/scylla:6.2.2";

    // ScyllaDB is the application target. Cassandra compatibility runs require explicit opt-in.
    readonly bool useScylla = !string.Equals(Environment.GetEnvironmentVariable("IFM_TEST_CQL_ENGINE"),
        "Cassandra", StringComparison.OrdinalIgnoreCase);

    readonly string scope;
    readonly bool includeCql;
    readonly bool includeRedis;
    readonly string[] scyllaWriteTimeoutArguments;
    readonly string runId = Guid.NewGuid().ToString("N")[..12];
    readonly Dictionary<string, string?> previousEnvironment = new(StringComparer.Ordinal);
    bool started;
    TestContainerLease? containerLease;

    /// <summary>Creates an isolated infrastructure owner for the named test scope.</summary>
    public IsolatedIntegrationInfrastructure(string scope, bool includeCql = true, bool includeRedis = false,
        int? scyllaConditionalWriteTimeoutMilliseconds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        this.scope = new string(scope.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        this.includeCql = includeCql;
        this.includeRedis = includeRedis;
        scyllaWriteTimeoutArguments = scyllaConditionalWriteTimeoutMilliseconds is { } timeout
            ? ["--cas-contention-timeout-in-ms", timeout.ToString(System.Globalization.CultureInfo.InvariantCulture),
               "--write-request-timeout-in-ms", timeout.ToString(System.Globalization.CultureInfo.InvariantCulture)]
            : [];
        if (this.scope.Length == 0)
            throw new ArgumentException("The infrastructure scope must contain a letter or digit.", nameof(scope));
    }

    string PostgresContainer => $"ifm-{scope}-pg-{runId}";
    string RedisContainer => $"ifm-{scope}-redis-{runId}";
    string NatsContainer => $"ifm-{scope}-nats-{runId}";
    string AuxiliaryNatsContainer => $"ifm-{scope}-nats-aux-{runId}";
    /// <summary>Gets the unique run identifier shared by every resource in this fixture.</summary>
    public string RunId => runId;

    string CqlContainer => $"ifm-{scope}-cql-{runId}";
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1822",Justification="Preserve the instance contract consumed by existing callers or BenchmarkDotNet reflection.")]

    /// <summary>Gets the PostgreSQL user created for the isolated instance.</summary>
    public string PostgresUser => "postgres";

    /// <summary>Gets the PostgreSQL password created for the isolated instance.</summary>
    public string PostgresPassword => scope == "domainactors"
        ? "ifm-benchmark-only" : "ifm-integration-fixture";

    /// <summary>Gets the unique PostgreSQL database name.</summary>
    public string PostgresDatabase => scope == "domainactors"
        ? $"ifm_eventlog_bench_{runId}_synthetic_host"
        : scope.StartsWith("eventlogbench", StringComparison.Ordinal) ? $"ifm_eventlog_bench_{runId}_{scope}"
        : $"ifm_{scope}_{runId}";

    /// <summary>Gets the unique CQL keyspace name.</summary>
    public string CqlKeyspace => $"ifm_{scope}_{runId}";

    /// <summary>Gets the isolated PostgreSQL connection string.</summary>
    public string PostgresConnectionString { get; private set; } = string.Empty;

    /// <summary>Gets the isolated Redis endpoint.</summary>
    public string RedisConnectionString { get; private set; } = string.Empty;
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1056",Justification="NATS clients and configuration consumers require the existing string endpoint contract.")]

    /// <summary>Gets the isolated NATS endpoint.</summary>
    public string NatsUrl { get; private set; } = string.Empty;
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1056",Justification="NATS clients and configuration consumers require the existing string endpoint contract.")]

    /// <summary>Gets the isolated NATS endpoint reserved for separately configured actor hosts.</summary>
    public string AuxiliaryNatsUrl { get; private set; } = string.Empty;
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1721",Justification="Preserve the existing fixture property and parameterized connection-string method contracts.")]

    /// <summary>Gets the isolated CQL connection string.</summary>
    public string CqlConnectionString { get; private set; } = string.Empty;

    /// <summary>Gets the mapped PostgreSQL port.</summary>
    public int PostgresPort { get; private set; }

    /// <summary>Gets the mapped CQL port.</summary>
    public int CqlPort { get; private set; }

    /// <summary>Owns only a broker for a child host; leaves shared database credentials and environment untouched.</summary>
    public async Task StartBrokerOnlyAsync()
    {
        if (started) throw new InvalidOperationException("The isolated integration infrastructure has already been started.");
        try
        {
            containerLease=await TestContainerLease.AcquireAsync(runId,[NatsContainer],0).ConfigureAwait(false);
            await DockerAsync(["run", "--detach", "--rm", "--name", NatsContainer, "--label", $"ifm.integration.run={runId}",
                "--publish", "127.0.0.1::4222", NatsImage, "--jetstream"]).ConfigureAwait(false);
            var port = await MappedPortAsync(NatsContainer, "4222/tcp").ConfigureAwait(false);
            NatsUrl = AuxiliaryNatsUrl = $"nats://127.0.0.1:{port}";
            await WaitForTcpAsync(port, "isolated child NATS").ConfigureAwait(false);
            started = true;
        }
        catch { await DisposeAsync().ConfigureAwait(false); throw; }
    }

    /// <summary>Starts all isolated services and waits until each is ready.</summary>
    public async Task StartAsync()
    {
        if (started)
            throw new InvalidOperationException("The isolated integration infrastructure has already been started.");

        try
        {
            containerLease=await TestContainerLease.AcquireAsync(runId,
                [PostgresContainer,NatsContainer,AuxiliaryNatsContainer,RedisContainer,CqlContainer],includeCql&&useScylla?1:0).ConfigureAwait(false);
            await (DockerAsync(["run", "--detach", "--rm", "--name", PostgresContainer, "--label", $"ifm.integration.run={runId}",
                "--publish", "127.0.0.1::5432", "--env", $"POSTGRES_USER={PostgresUser}",
                "--env", $"POSTGRES_PASSWORD={PostgresPassword}", "--env", $"POSTGRES_DB={PostgresDatabase}", PostgresImage])).ConfigureAwait(false);
            if (includeRedis) await (DockerAsync(["run", "--detach", "--rm", "--name", RedisContainer, "--label", $"ifm.integration.run={runId}",
                "--publish", "127.0.0.1::6379", RedisImage])).ConfigureAwait(false);
            await (DockerAsync(["run", "--detach", "--rm", "--name", NatsContainer, "--label", $"ifm.integration.run={runId}",
                "--publish", "127.0.0.1::4222", NatsImage, "--jetstream"])).ConfigureAwait(false);
            if (scope == "domainactors")
                await (DockerAsync(["run", "--detach", "--rm", "--name", AuxiliaryNatsContainer, "--label", $"ifm.integration.run={runId}",
                    "--publish", "127.0.0.1::4222", NatsImage, "--jetstream"])).ConfigureAwait(false);
            if (includeCql && useScylla)
                await (DockerAsync(["run", "--detach", "--rm", "--name", CqlContainer, "--label", $"ifm.integration.run={runId}",
                    "--publish", "127.0.0.1::9042", "--memory", "3g", ScyllaImage,
                    "--smp", "1", "--memory", "1G", "--overprovisioned", "1", "--developer-mode", "1",
                    .. scyllaWriteTimeoutArguments])).ConfigureAwait(false);
            else if (includeCql)
                await (DockerAsync(["run", "--detach", "--rm", "--name", CqlContainer, "--label", $"ifm.integration.run={runId}",
                    "--publish", "127.0.0.1::9042", "--memory", "2g", "--env", "MAX_HEAP_SIZE=512M",
                    "--env", "HEAP_NEWSIZE=100M", CassandraImage])).ConfigureAwait(false);

            PostgresPort = await (MappedPortAsync(PostgresContainer, "5432/tcp")).ConfigureAwait(false);
            var redisPort = includeRedis ? await (MappedPortAsync(RedisContainer, "6379/tcp")).ConfigureAwait(false) : 0;
            var natsPort = await (MappedPortAsync(NatsContainer, "4222/tcp")).ConfigureAwait(false);
            CqlPort = includeCql ? await (MappedPortAsync(CqlContainer, "9042/tcp")).ConfigureAwait(false) : 0;
            var auxiliaryNatsPort = scope == "domainactors"
                ? await (MappedPortAsync(AuxiliaryNatsContainer, "4222/tcp")).ConfigureAwait(false) : natsPort;

            PostgresConnectionString = $"Host=127.0.0.1;Port={PostgresPort};Database={PostgresDatabase};SSL Mode=Disable;Pooling=true";
            RedisConnectionString = includeRedis ? $"127.0.0.1:{redisPort},abortConnect=false" : string.Empty;
            NatsUrl = $"nats://127.0.0.1:{natsPort}";
            CqlConnectionString = includeCql ? GetCqlConnectionString(CqlKeyspace) : string.Empty;

            AuxiliaryNatsUrl = $"nats://127.0.0.1:{auxiliaryNatsPort}";
            SetCredentialEnvironment("POSTGRES_DEV_KEY", PostgresUser, PostgresPassword);
            SetCredentialEnvironment("POSTGRES_TEST_KEY", PostgresUser, PostgresPassword);
            if (includeCql)
            {
                // Disposable CQL images use AllowAllAuthenticator. Supply fixture-owned
                // client credentials so a clean CI host never needs development secrets.
                SetCredentialEnvironment("SCYLLADB_DEV_KEY", "cassandra", "cassandra");
                SetCredentialEnvironment("SCYLLADB_TEST_KEY", "cassandra", "cassandra");
            }

            await (WaitForPostgresAsync()).ConfigureAwait(false);
            if (includeRedis) await (WaitForTcpAsync(redisPort, "Redis")).ConfigureAwait(false);
            await (WaitForTcpAsync(natsPort, "NATS")).ConfigureAwait(false);
            if (includeCql)
            {
                await (WaitForCqlAsync()).ConfigureAwait(false);
                await (CqlAsync($"CREATE KEYSPACE IF NOT EXISTS {CqlKeyspace} WITH replication = {{'class':'SimpleStrategy','replication_factor':1}};")).ConfigureAwait(false);
            }
            await (WaitForTcpAsync(auxiliaryNatsPort, "auxiliary NATS")).ConfigureAwait(false);
            started = true;
        }
        catch
        {
            await (DisposeAsync()).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Builds a connection string for a keyspace hosted by this isolated CQL container.</summary>
    public string GetCqlConnectionString(string keyspace)
    {
        ValidateCqlIdentifier(keyspace);
        if (CqlPort <= 0)
            throw new InvalidOperationException("The isolated CQL container has not started.");
        return $"Contact Points=127.0.0.1;Port={CqlPort};Default Keyspace={keyspace}";
    }

    /// <summary>Creates a keyspace in this isolated CQL container when it does not exist.</summary>
    public async Task EnsureCqlKeyspaceAsync(string keyspace)
    {
        ValidateCqlIdentifier(keyspace);
        await (CqlAsync($"CREATE KEYSPACE IF NOT EXISTS {keyspace} WITH replication = {{'class':'SimpleStrategy','replication_factor':1}};")).ConfigureAwait(false);
    }
    /// <summary>Restarts only this fixture's broker while retaining its file-backed stream storage.</summary>
    public async Task RestartNatsAsync()
    {
        if (!started) throw new InvalidOperationException("Fixture is not running.");
        await DockerAsync(["restart", NatsContainer]).ConfigureAwait(false);
        var port = await MappedPortAsync(NatsContainer, "4222/tcp").ConfigureAwait(false);
        NatsUrl = $"nats://127.0.0.1:{port}";
        await WaitForTcpAsync(port, "restarted NATS").ConfigureAwait(false);
    }

    static void ValidateCqlIdentifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
            throw new ArgumentException("CQL identifiers may contain only ASCII letters, digits, and underscores.", nameof(value));
    /// <inheritdoc />
    }
    // Test images declare anonymous data volumes. Remove them with their owning containers;
    // --rm also covers a container exiting before the fixture reaches DisposeAsync.
    public async ValueTask DisposeAsync()
    {
        var lease=containerLease;containerLease=null;
        try {if(lease is not null)await lease.DisposeAsync().ConfigureAwait(false);}
        finally
        {
            foreach (var (name, value) in previousEnvironment) Environment.SetEnvironmentVariable(name, value);
            previousEnvironment.Clear();started = false;
        }
    }

    void SetCredentialEnvironment(string name, string userId, string password)
    {
        previousEnvironment.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, JsonSerializer.Serialize(new
        {
            userid = userId,
            password
        }));
    }

    async Task WaitForPostgresAsync()
    {
        var deadline = DateTimeOffset.UtcNow.AddMinutes(1);
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                // The image's initialization server accepts Unix-socket probes before
                // its final TCP listener starts. Require the same transport clients use.
                await (DockerAsync(["exec", PostgresContainer, "pg_isready", "--host", "127.0.0.1", "--username", PostgresUser, "--dbname", PostgresDatabase])).ConfigureAwait(false);
                return;
            }
            catch (InvalidOperationException)
            {
                await (Task.Delay(250)).ConfigureAwait(false);
            }
        }

        throw new TimeoutException("The disposable PostgreSQL container did not become ready.");
    }

    async Task WaitForCqlAsync()
    {
        var deadline = DateTimeOffset.UtcNow.AddMinutes(2);
        Exception? lastFailure = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                await (CqlAsync("SELECT now() FROM system.local;")).ConfigureAwait(false);
                return;
            }
            catch (InvalidOperationException error)
            {
                lastFailure = error;
                await (Task.Delay(500)).ConfigureAwait(false);
            }
        }

        throw new TimeoutException("The disposable CQL node did not become ready.", lastFailure);
    }

    async Task CqlAsync(string cql)
        => _ = await (DockerAsync(["exec", CqlContainer, "cqlsh", "-e", cql])).ConfigureAwait(false);

    static async Task WaitForTcpAsync(int port, string service)
    {
        var deadline = DateTimeOffset.UtcNow.AddMinutes(1);
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                using var client = new TcpClient();
                await (client.ConnectAsync(IPAddress.Loopback, port)).ConfigureAwait(false);
                return;
            }
            catch (SocketException)
            {
                await (Task.Delay(250)).ConfigureAwait(false);
            }
        }

        throw new TimeoutException($"The disposable {service} container on port {port} did not become ready.");
    }

    async Task<int> MappedPortAsync(string container, string containerPort)
    {
        var output = await (DockerAsync(["port", container, containerPort])).ConfigureAwait(false);
        var endpoint = output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Single();
        return int.Parse(endpoint[(endpoint.LastIndexOf(':') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
    }

    async Task<string> DockerAsync(IReadOnlyList<string> arguments, bool allowFailure = false)
    {
        if(arguments[0]=="run" && containerLease is not null)
            arguments=["run",..containerLease.DockerLabels,..arguments.Skip(1)];
        var start = new ProcessStartInfo
        {
            FileName = "docker",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException("Docker could not be started.");
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        await (process.WaitForExitAsync()).ConfigureAwait(false);
        var output = await (outputTask).ConfigureAwait(false);
        var error = await (errorTask).ConfigureAwait(false);
        if (!allowFailure && process.ExitCode != 0)
            throw new InvalidOperationException($"Docker failed with exit code {process.ExitCode}: {error}");
        return output.Trim();
    }
}
