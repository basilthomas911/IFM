using System.Security.Cryptography;
using System.Text;

internal sealed partial class BacktestingResidentFinancialResources
{
    internal sealed record ResidentInfrastructure(string Contract, Guid GroupId, string HostMarker,
        string RuntimePrincipal, string NatsServerId, string NatsPrincipal, string NatsPassword,
        string SubjectPrefix, string StreamName, string DurableConsumerName,
        string EventStreamName, string EventConsumerPrefix)
    {
        // Credentials are intentionally persisted only in the ACL-protected private file.
        public override string ToString() => Contract + "/" + GroupId.ToString("N");
    }
    ResidentInfrastructure? residentInfrastructure;
    IReadOnlyDictionary<string, string?>? residentConfigurationTemplates;
    string ResidentInfrastructureDirectory => Path.Combine(profile.PrivateRoot, "resident-infrastructure");

    /// <summary>Provision/load the application's NATS identity once. This starts no financial
    /// actor and creates no Run database. Ordinary Run never calls NATS configuration APIs.</summary>
    public async Task<Dictionary<string, string?>> PrepareResidentInfrastructureAsync(CancellationToken token)
    {
        if (!initialized || setup is null) throw new InvalidOperationException("BACKTEST.RESOURCES.HOST_STARTUP_REQUIRED");
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            // BindSetup already validated authoring. Capture immutable string templates once;
            // Run substitutes its private data target without revalidating/repreparing setup.
            residentConfigurationTemplates ??= setup.ConfigurationTemplates.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            if (residentInfrastructure is { } ready) return ResidentConfiguration(ready);
            var directory = ResidentInfrastructureDirectory;
            var privatePath = Path.Combine(directory, "runtime-private.json");
            var readyPath = Path.Combine(directory, "infrastructure-ready.json");
            if (Directory.Exists(directory))
            {
                if (!File.Exists(privatePath) || !File.Exists(readyPath))
                    throw new InvalidOperationException("BACKTEST.RESOURCES.RESIDENT_INFRASTRUCTURE_RECOVERY_PENDING");
                var saved = Read<ResidentInfrastructure>(privatePath);
                RequireResidentInfrastructure(saved, HostMarker, profile.RuntimePrincipal, profile.NatsServerId);
                using var receipt = Read<System.Text.Json.JsonDocument>(readyPath);
                var value = receipt.RootElement;
                if (value.GetProperty("Contract").GetString() != "Backtesting.ResidentFinancialInfrastructureReady.v1" ||
                    value.GetProperty("GroupId").GetGuid() != saved.GroupId || value.GetProperty("HostMarker").GetString() != HostMarker)
                    throw new InvalidDataException("BACKTEST.RESOURCES.RESIDENT_INFRASTRUCTURE_RECEIPT_MISMATCH");
                // InitializeAsync already verified the exact owned infrastructure/revision.
                await AuthenticateRunAsync(saved.NatsPrincipal, saved.NatsPassword, token).ConfigureAwait(false);
                residentInfrastructure = saved;
                return ResidentConfiguration(saved);
            }

            EnsurePrivateDirectory(directory);
            var group = Guid.NewGuid(); var id = group.ToString("N");
            var created = new ResidentInfrastructure("Backtesting.ResidentFinancialInfrastructure.v1", group,
                HostMarker, profile.RuntimePrincipal, profile.NatsServerId, "ifm_ram_" + id,
                Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)), "ifm.backtest." + id,
                "ifm_backtest_" + id, "ifm_backtest_" + id,
                "ifm_backtest_events_" + id, "ifm_backtest_" + id);
            WriteImmutable(Path.Combine(directory, "infrastructure-intent.json"), new
            {
                created.Contract, created.GroupId, HostMarker, created.NatsPrincipal,
                FinancialEffects = false, SharedAcrossRuns = true
            });
            await RequireOwnedInfrastructureAsync(token).ConfigureAwait(false);
            var old = await File.ReadAllTextAsync(profile.NatsConfigurationPath, token).ConfigureAwait(false);
            var candidate = AppendNatsAccount(old, created.NatsPrincipal, created.NatsPassword);
            WritePrivateText(Path.Combine(directory, "nats-before-private.conf"), old);
            WritePrivateText(Path.Combine(directory, "nats-candidate-private.conf"), candidate);
            await DockerAsync(["exec", "-i", profile.NatsContainerId, "nats-server", "-t", "-c", "/dev/stdin"], token, candidate).ConfigureAwait(false);
            if (Hash(profile.NatsConfigurationPath) != expectedNatsHash)
                throw new InvalidDataException("BACKTEST.RESOURCES.INFRASTRUCTURE_PIN_CHANGED");
            WriteImmutable(privatePath, created);
            await File.WriteAllTextAsync(profile.NatsConfigurationPath, candidate, new UTF8Encoding(false), token).ConfigureAwait(false);
            expectedNatsHash = Hash(profile.NatsConfigurationPath);
            await DockerAsync(["kill", "--signal", "HUP", profile.NatsContainerId], token).ConfigureAwait(false);
            await RequireOwnedInfrastructureAsync(token).ConfigureAwait(false);
            await AuthenticateRunAsync(created.NatsPrincipal, created.NatsPassword, token).ConfigureAwait(false);
            SaveOwnedNatsRevision();
            WriteImmutable(readyPath, new
            {
                Contract = "Backtesting.ResidentFinancialInfrastructureReady.v1", created.GroupId, HostMarker,
                created.NatsPrincipal, created.SubjectPrefix, created.StreamName, created.DurableConsumerName,
                created.EventStreamName, created.EventConsumerPrefix, profile.NatsServerId,
                NatsConfigurationSha256 = expectedNatsHash, SharedAcrossRuns = true, RevokeOnRunRetirement = false
            });
            residentInfrastructure = created;
            return ResidentConfiguration(created);
        }
        finally { serial.Release(); }
    }

    internal static void RequireResidentInfrastructure(ResidentInfrastructure value, string marker, string principal, string server)
    {
        var id = value.GroupId.ToString("N");
        if (value.Contract != "Backtesting.ResidentFinancialInfrastructure.v1" || value.GroupId == Guid.Empty ||
            value.HostMarker != marker || value.RuntimePrincipal != principal || value.NatsServerId != server ||
            value.NatsPrincipal != "ifm_ram_" + id || value.NatsPassword is not { Length: 64 } || !value.NatsPassword.All(char.IsAsciiHexDigitLower) ||
            value.SubjectPrefix != "ifm.backtest." + id || value.StreamName != "ifm_backtest_" + id ||
            value.DurableConsumerName != "ifm_backtest_" + id || value.EventStreamName != "ifm_backtest_events_" + id ||
            value.EventConsumerPrefix != "ifm_backtest_" + id)
            throw new InvalidDataException("BACKTEST.RESOURCES.RESIDENT_INFRASTRUCTURE_OWNERSHIP_MISMATCH");
    }
    internal static Dictionary<string, string?> ResidentConfiguration(ResidentInfrastructure value) => new()
    {
        ["Nats:Username"] = value.NatsPrincipal, ["Nats:Password"] = value.NatsPassword,
        ["Backtesting:Financial:Lifetime"] = "ResidentApplication",
        ["Backtesting:Financial:ResidentGroupId"] = value.GroupId.ToString("D"),
        ["Backtesting:Financial:SubjectPrefix"] = value.SubjectPrefix,
        ["Backtesting:Financial:StreamName"] = value.StreamName,
        ["Backtesting:Financial:DurableConsumerName"] = value.DurableConsumerName,
        ["Backtesting:Financial:EventStreamName"] = value.EventStreamName,
        ["Backtesting:Financial:EventConsumerPrefix"] = value.EventConsumerPrefix
    };
}
