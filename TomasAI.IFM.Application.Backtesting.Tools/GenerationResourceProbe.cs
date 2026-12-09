using System.Diagnostics;
using System.Security.Cryptography;
using System.Net.Sockets;
using System.Text.Json;
using Cassandra;
using NATS.Client.Core;
using NATS.Client.JetStream.Models;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;

/// <summary>Qualifications for real owned empty stores only; no market, strategy, broker or order worker is created.</summary>
internal sealed class GenerationResourceProbe
{
    readonly string credentialsPath, evidenceRoot, manifestPath, script;
    readonly BacktestingRunTargets targets;
    public string ManifestSha256 { get; }
    public string QuiescenceSha256 { get; }
    public bool CleanupCompleted { get; private set; }
    internal string ManifestPath => manifestPath;
    internal BacktestingRunTargets Targets => targets;

    GenerationResourceProbe(string credentialsPath, string evidenceRoot, string manifestPath, string script,
        BacktestingRunTargets targets, string hash, string quiescenceHash) =>
        (this.credentialsPath, this.evidenceRoot, this.manifestPath, this.script, this.targets, ManifestSha256, QuiescenceSha256) =
        (credentialsPath, evidenceRoot, manifestPath, script, targets, hash, quiescenceHash);

    public static async Task<GenerationResourceProbe> CreateAsync(string credentialsPath, string evidencePath,
        string instance, Guid runId, CancellationToken token, GenerationResourceProbe? previous = null)
    {
        var evidence = Path.GetDirectoryName(Path.GetFullPath(evidencePath))!;
        using var infrastructure = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(evidence, "infrastructure.json"), token));
        if (infrastructure.RootElement.GetProperty("Instance").GetString() != instance) throw new InvalidDataException("Infrastructure proof instance differs.");
        var containers = infrastructure.RootElement.GetProperty("Containers").EnumerateArray()
            .ToDictionary(row => row.GetProperty("Name").GetString()!, row => row.GetProperty("Id").GetString()!);
        var targets = new BacktestingRunTargets(new ReplayGeneration(runId, 1), instance, "E:/IFM/Backtesting");
        var predecessor = previous is null ? null : new { previous.targets.Identity.RunId,
            previous.targets.Identity.Generation, TargetSha256 = previous.ManifestSha256 };
        var manifest = previous is null
            ? JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Targets = targets, Containers = containers })
            : JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Targets = targets, Containers = containers, PreviousRun = predecessor });
        var hash = Convert.ToHexStringLower(SHA256.HashData(manifest));
        var manifestPath = Path.Combine(evidence, "generation-manifests", runId.ToString("N") + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(manifestPath)!);
        await WriteOrVerifyAsync(manifestPath, manifest, token);
        var proof = previous is null
            ? JsonSerializer.SerializeToUtf8Bytes(new { RunId = runId, Generation = 1, TradingWorkers = Array.Empty<object>(),
                Scope = "ResourceQualificationOnly", TargetSha256 = hash })
            : JsonSerializer.SerializeToUtf8Bytes(new { RunId = runId, Generation = 1, TradingWorkers = Array.Empty<object>(),
                Scope = "ResourceQualificationOnly", TargetSha256 = hash, RetiringRuns = new[] { predecessor } });
        await WriteOrVerifyAsync(Path.ChangeExtension(manifestPath, ".quiescence.json"), proof, token);
        var script = Path.GetFullPath(Path.Combine(FindRepository(), "scripts/Backtesting/Manage-BacktestingRunResources.py"));
        return new(credentialsPath, evidence, manifestPath, script, targets, hash, Convert.ToHexStringLower(SHA256.HashData(proof)));
    }

    static async Task WriteOrVerifyAsync(string path, byte[] bytes, CancellationToken token)
    {
        if (File.Exists(path))
        {
            if (!(await File.ReadAllBytesAsync(path, token)).AsSpan().SequenceEqual(bytes))
                throw new InvalidDataException("Existing qualification evidence differs; refusing replacement.");
            return;
        }
        await File.WriteAllBytesAsync(path, bytes, token);
    }

    public async Task VerifyAsync(List<string> checks, CancellationToken token)
    {
        try
        {
            await ManageAsync("prepare", token);
            var first = await SecretsAsync(token);
            await ExerciseOwnedStoresAsync(first, token);
            checks.Add("GenerationRuntimeUsesOwnedPostgresScyllaAndNatsAccount");
            await File.WriteAllTextAsync(Path.Combine(targets.MutableDirectory, "qualification-cache.txt"), "owned disposable marker", token);
            await ManageAsync("retire", token);
            await ManageAsync("retire", token); // Idempotent repeated cleanup.
            await ManageAsync("prepare", token);
            var second = await SecretsAsync(token);
            Require(first.GetProperty("pg").GetString() != second.GetProperty("pg").GetString(), "Fresh run credential was reused.");
            await using (var connection = Postgres(second))
            {
                await connection.OpenAsync(token);
                await using var query = new NpgsqlCommand("SELECT count(*) FROM information_schema.tables WHERE table_schema='run_probe'", connection);
                Require(Convert.ToInt64(await query.ExecuteScalarAsync(token)) == 0, "Previous PostgreSQL rows/schema survived reset.");
            }
            using (var cluster = Scylla(second))
            using (var session = await cluster.ConnectAsync().WaitAsync(token))
            {
                var rows = await session.ExecuteAsync(new SimpleStatement("SELECT table_name FROM system_schema.tables WHERE keyspace_name=? AND table_name=?", targets.ScyllaKeyspace, "reset_probe"));
                Require(!rows.Any(), "Previous Scylla rows/schema survived reset.");
            }
            await using (var manager = Nats(second))
            {
                var js = await manager.GetJetStreamContextAsync("nats://127.0.0.1:14222", token);
                var account = await js.GetAccountInfoAsync(token);
                Require(account.Streams == 0, "Previous JetStream streams survived reset.");
            }
            Require(!File.Exists(Path.Combine(targets.MutableDirectory, "qualification-cache.txt")), "Prior mutable cache survived reset.");
            checks.Add("SecondPreparationHasEmptyStoresBusAndMutableFilesWithNewCredentials");
            await RequireOldPostgresDeniedAsync(first, token);
            checks.Add("PreviousPostgresCredentialCannotConnectAfterFreshPreparation");
            await RequireOldScyllaDeniedAsync(first, token);
            checks.Add("PreviousScyllaCredentialCannotConnectAfterFreshPreparation");
            await RequireOldNatsDeniedAsync(first, token);
            checks.Add("PreviousNatsCredentialCannotConnectAfterFreshPreparation");
        }
        finally
        {
            if (File.Exists(MetadataPath()))
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                await ManageAsync("retire", cleanup.Token);
            }
            CleanupCompleted = true;
        }
    }

    internal async Task ExerciseOwnedStoresAsync(JsonElement secrets, CancellationToken token)
    {
        await using (var connection = Postgres(secrets))
        {
            await connection.OpenAsync(token);
            await using var query = new NpgsqlCommand("CREATE SCHEMA run_probe; CREATE TABLE run_probe.marker(id int PRIMARY KEY); INSERT INTO run_probe.marker VALUES(1); CREATE SEQUENCE public.backtesting_permission_probe_seq; SELECT nextval('public.backtesting_permission_probe_seq');", connection);
            Require(Convert.ToInt64(await query.ExecuteScalarAsync(token)) == 1,
                "The restricted run credential cannot initialize the normal public event/sequence schema.");
        }
        using (var cluster = Scylla(secrets))
        using (var session = await cluster.ConnectAsync().WaitAsync(token))
        {
            await session.ExecuteAsync(new SimpleStatement($"CREATE TABLE {targets.ScyllaKeyspace}.reset_probe(id int PRIMARY KEY)"));
            await session.ExecuteAsync(new SimpleStatement($"INSERT INTO {targets.ScyllaKeyspace}.reset_probe(id) VALUES(1)"));
        }
        await using var manager = Nats(secrets);
        var js = await manager.GetJetStreamContextAsync("nats://127.0.0.1:14222", token);
        await js.CreateStreamAsync(new StreamConfig("RESET_QUAL", ["backtest.reset.qualification"]) { Storage = StreamConfigStorage.Memory }, token);
    }

    internal async Task RequireOldPostgresDeniedAsync(JsonElement old, CancellationToken token)
    {
        await using var connection = Postgres(old);
        try { await connection.OpenAsync(token); }
        catch (PostgresException error) when (error.SqlState is PostgresErrorCodes.InvalidPassword or PostgresErrorCodes.InvalidAuthorizationSpecification) { return; }
        throw new InvalidDataException("Old generation credential was still accepted.");
    }

    internal async Task RequireOldScyllaDeniedAsync(JsonElement old, CancellationToken token)
    {
        using var cluster = Scylla(old);
        try { using var session = await cluster.ConnectAsync().WaitAsync(token); }
        catch (AuthenticationException) { return; }
        catch (NoHostAvailableException error) when (error.Errors.Count > 0 && error.Errors.Values.All(value => value is AuthenticationException)) { return; }
        throw new InvalidDataException("Old Scylla credential was still accepted.");
    }

    internal async Task RequireOldNatsDeniedAsync(JsonElement old, CancellationToken token)
    {
        using var socket = new TcpClient();
        await socket.ConnectAsync("127.0.0.1", 14222, token);
        await using var stream = socket.GetStream();
        using var reader = new StreamReader(stream, leaveOpen: true);
        await using var writer = new StreamWriter(stream, leaveOpen: true) { AutoFlush = true, NewLine = "\r\n" };
        Require((await reader.ReadLineAsync(token))?.StartsWith("INFO ", StringComparison.Ordinal) == true, "Expected the dedicated NATS protocol.");
        var authentication = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["user"] = targets.RuntimePrincipal, ["pass"] = old.GetProperty("nats").GetString()!, ["verbose"] = false
        });
        await writer.WriteLineAsync(("CONNECT " + authentication).AsMemory(), token);
        await writer.WriteLineAsync("PING".AsMemory(), token);
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var response = await reader.ReadLineAsync(token);
            if (response is not null && response.StartsWith("-ERR", StringComparison.OrdinalIgnoreCase) &&
                response.Contains("Authorization Violation", StringComparison.OrdinalIgnoreCase)) return;
            if (response is null || response == "PONG") break;
            if (response == "PING") await writer.WriteLineAsync("PONG".AsMemory(), token);
        }
        throw new InvalidDataException("Old NATS credential did not receive an explicit authentication denial.");
    }

    NpgsqlConnection Postgres(JsonElement secrets) => new(new NpgsqlConnectionStringBuilder
    {
        Host = "127.0.0.1", Port = 15432, Database = targets.PostgresDatabase,
        Username = targets.RuntimePrincipal, Password = secrets.GetProperty("pg").GetString(), Pooling = false, Timeout = 5, CommandTimeout = 10
    }.ConnectionString);
    Cluster Scylla(JsonElement secrets) => Cluster.Builder().AddContactPoint("127.0.0.1").WithPort(19042)
        .WithCredentials(targets.RuntimePrincipal, secrets.GetProperty("scylla").GetString())
        .WithSocketOptions(new SocketOptions().SetConnectTimeoutMillis(5000).SetReadTimeoutMillis(5000)).Build();
    NatsConnectionManager Nats(JsonElement secrets) => new(NatsRequestReplyMode.SharedInbox,
        new NatsAuthOpts { Username = targets.RuntimePrincipal, Password = secrets.GetProperty("nats").GetString() });

    internal async Task<JsonElement> SecretsAsync(CancellationToken token)
    {
        using var value = JsonDocument.Parse(await File.ReadAllBytesAsync(MetadataPath(), token));
        return value.RootElement.GetProperty("Secrets").Clone();
    }
    string MetadataPath() => Path.Combine(Path.GetDirectoryName(credentialsPath)!, "generations", Path.GetFileName(targets.MutableDirectory) + ".json");

    internal async Task ManageAsync(string action, CancellationToken token)
    {
        var info = new ProcessStartInfo("python") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { script, action, "--state-directory", Path.GetDirectoryName(credentialsPath)!, "--evidence-directory", evidenceRoot, "--manifest", manifestPath })
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Owned infrastructure adapter did not start.");
        var output = process.StandardOutput.ReadToEndAsync(token);
        var error = process.StandardError.ReadToEndAsync(token);
        try { await process.WaitForExitAsync(token); }
        catch { if (!process.HasExited) process.Kill(entireProcessTree: true); throw; }
        var text = await output; var diagnostic = await error;
        // Passwords are redacted inside the adapter. Persist its technical diagnostic, never its secret files.
        await File.AppendAllTextAsync(Path.Combine(evidenceRoot, "generation-resource-adapter.log"), action + ": " + text + diagnostic, token);
        if (process.ExitCode != 0) throw new InvalidOperationException("Owned generation resource adapter failed at " + action + "; inspect its redacted evidence log.");
    }

    static string FindRepository([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        for (var root = new DirectoryInfo(Path.GetDirectoryName(source)!); root is not null; root = root.Parent)
            if (File.Exists(Path.Combine(root.FullName, "TomasAI.IFM.sln"))) return root.FullName;
        throw new DirectoryNotFoundException("Source repository is required for this qualification adapter.");
    }
    static void Require(bool condition, string detail) { if (!condition) throw new InvalidDataException(detail); }
}
