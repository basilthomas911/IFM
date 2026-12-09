using Cassandra;
using Npgsql;
using System.Text.Json;

// This qualification command uses only dedicated loopback endpoints and disposable probe stores.
// It never accepts a connection string or uses application/Development configuration.
internal static class HostStorageProbe
{
    public static async Task<int> RunAsync(string credentialsPath, string outputPath)
    {
        var credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(
            await File.ReadAllTextAsync(Path.GetFullPath(credentialsPath)))!;
        var checks = new List<object>();
        var passed = true;
        async Task Check(string name, Func<Task> action)
        {
            try { await action(); checks.Add(new { Name = name, Status = "Passed", ErrorType = (string?)null }); }
            catch (Exception error)
            {
                passed = false;
                // Driver exception messages can contain connection details. Retain the type only.
                checks.Add(new { Name = name, Status = "Failed", ErrorType = error.GetType().FullName });
            }
        }
        NpgsqlConnection Connection(string database) => new(new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1", Port = 15432, Database = database,
            Username = "ifm_backtest_runtime", Password = credentials["pg-runtime"],
            Timeout = 5, CommandTimeout = 5, Pooling = false
        }.ConnectionString);
        await Check("WindowsNpgsqlRuntimeReadsOwnedProbe", async () =>
        {
            await using var connection = Connection("ifm_backtest_permission_probe");
            await connection.OpenAsync();
            await using var query = new NpgsqlCommand("SELECT count(*) FROM public.backtest_permission_probe", connection);
            _ = await query.ExecuteScalarAsync();
        });
        await Check("WindowsNpgsqlRuntimeCannotConnectControl", async () =>
        {
            await using var connection = Connection("ifm_backtest_control");
            try { await connection.OpenAsync(); }
            catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InsufficientPrivilege) { return; }
            throw new InvalidOperationException("Expected control connection denial.");
        });
        await Check("WindowsScyllaDriverRuntimeReadsOwnedProbeAndDeniesProtectedProbe", async () =>
        {
            using var cluster = Cluster.Builder().AddContactPoint("127.0.0.1").WithPort(19042)
                .WithCredentials("ifm_backtest_runtime", credentials["scylla-runtime"])
                .WithSocketOptions(new SocketOptions().SetConnectTimeoutMillis(5000).SetReadTimeoutMillis(5000))
                .Build();
            using var session = await cluster.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(20));
            await session.ExecuteAsync(new SimpleStatement("SELECT * FROM ifm_ticks_backtest_permission_probe.probe")).WaitAsync(TimeSpan.FromSeconds(15));
            try
            {
                await session.ExecuteAsync(new SimpleStatement("SELECT * FROM ifm_development_denied_probe.probe"));
            }
            catch (UnauthorizedException) { return; }
            throw new InvalidOperationException("Expected protected probe denial.");
        });
        var report = new { Status = passed ? "Passed" : "Failed", InstanceId = credentials["instance"], Checks = checks };
        var output = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(report));
        return passed ? 0 : 1;
    }
}
