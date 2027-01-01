using System.Reflection;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

/// <summary>Configuration/ownership guards only. No Docker, NATS connection, SQL or financial operation.</summary>
public sealed class BacktestingResidentFinancialGroupResourcesTests
{
    static BacktestingPreparedFinancialHostSetup Setup()
    {
        var options = EsDailySnapshotJson.CreateOptions(); options.PropertyNameCaseInsensitive = true;
        var value = JsonSerializer.Deserialize<BacktestingPreparedFinancialHostSetup>(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "normal-financial-setup.candidate.json")), options)!;
        value.Validate(); return value;
    }
    static BacktestingResidentFinancialResources.ResidentInfrastructure Group(string marker = "fixture-owner")
    {
        var id = Guid.NewGuid(); var key = id.ToString("N");
        return new("Backtesting.ResidentFinancialInfrastructure.v1", id, marker, "ifm_bt_fixture", "fixture-server",
            "ifm_ram_" + key, new('a', 64), "ifm.backtest." + key, "ifm_backtest_" + key,
            "ifm_backtest_" + key, "ifm_backtest_events_" + key, "ifm_backtest_" + key);
    }
    static BacktestingResidentRunContext Run() => new(Guid.NewGuid(), 1, Guid.NewGuid(), 1, ["MorningBull"],
        new(Guid.NewGuid(), new(2026, 11, 4), new(2026, 11, 4), 100000, new('a', 64), new('b', 64)));

    [Fact]
    public void Independent_run_targets_share_one_nats_identity_and_namespace_without_mutating_templates()
    {
        var templates = Setup().ConfigurationTemplates; var group = Group(); var firstId = Guid.NewGuid(); var secondId = Guid.NewGuid();
        var first = BacktestingResidentFinancialResources.RunSnapshotConfiguration(templates, group, firstId);
        var second = BacktestingResidentFinancialResources.RunSnapshotConfiguration(templates, group, secondId);
        Assert.Equal("ifm_ram_" + firstId.ToString("N"), new NpgsqlConnectionStringBuilder(first["Storage:PostgresConnection"]).Database);
        Assert.Equal("ifm_ram_" + secondId.ToString("N"), new NpgsqlConnectionStringBuilder(second["Storage:PostgresConnection"]).Database);
        foreach (var key in BacktestingResidentFinancialResources.ResidentConfiguration(group).Keys) Assert.Equal(first[key], second[key]);
        Assert.Equal(group.NatsPrincipal, first["Nats:Username"]);
        Assert.Equal("ResidentApplication", first["Backtesting:Financial:Lifetime"]);
        Assert.Equal(group.GroupId.ToString("D"), first["Backtesting:Financial:ResidentGroupId"]);
        Assert.Contains("{RunId}", templates["Storage:PostgresConnection"]!);
        Assert.Contains("{RunId}", templates["Nats:Username"]!);
        first["Nats:Username"] = "caller-edited-copy";
        Assert.Equal(group.NatsPrincipal, second["Nats:Username"]);
    }

    [Fact]
    public void Run_configuration_does_not_revalidate_or_prepare_the_saved_financial_setup()
    {
        // This narrow already-bound template map has no deployment/financial recipe to initialize.
        var templates = new Dictionary<string, string?> { ["Storage:PostgresConnection"] = "Host=127.0.0.1;Database=ifm_ram_{RunId}" };
        var result = BacktestingResidentFinancialResources.RunSnapshotConfiguration(templates, Group(), Guid.NewGuid());
        Assert.Equal("ResidentApplication", result["Backtesting:Financial:Lifetime"]);
    }

    [Fact]
    public void Wrong_data_target_and_empty_run_are_rejected_before_any_allocation()
    {
        var wrong = new Dictionary<string, string?> { ["Storage:PostgresConnection"] = "Host=127.0.0.1;Database=ifm_development" };
        Assert.Throws<InvalidDataException>(() => BacktestingResidentFinancialResources.RunSnapshotConfiguration(wrong, Group(), Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => BacktestingResidentFinancialResources.RunSnapshotConfiguration(wrong, Group(), Guid.Empty));
    }

    [Theory]
    [InlineData("marker")][InlineData("role")][InlineData("server")][InlineData("namespace")][InlineData("credential")]
    public void Saved_group_cannot_be_rebound_to_foreign_or_changed_infrastructure(string fault)
    {
        var group = Group(); group = fault switch
        {
            "marker" => group with { HostMarker = "foreign" },
            "role" => group with { RuntimePrincipal = "foreign" },
            "server" => group with { NatsServerId = "foreign" },
            "namespace" => group with { SubjectPrefix = "development" },
            _ => group with { NatsPassword = "unsafe-credential" }
        };
        Assert.Throws<InvalidDataException>(() => BacktestingResidentFinancialResources.RequireResidentInfrastructure(
            group, "fixture-owner", "ifm_bt_fixture", "fixture-server"));
    }

    [Fact]
    public void Group_diagnostic_string_does_not_expose_private_credentials()
    {
        var group = Group(); Assert.DoesNotContain(group.NatsPassword, group.ToString());
    }

    [Fact]
    public async Task Startup_and_seed_guards_run_before_resource_effects()
    {
        var f = new Fixture();
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Resources.PrepareResidentInfrastructureAsync(default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Resources.PrepareRunSnapshotAsync(Run(), default).AsTask());
        f.Ready();
        Assert.Equal("BACKTEST.RESOURCES.RESIDENT_INFRASTRUCTURE_REQUIRED", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            f.Resources.PrepareRunSnapshotAsync(Run(), default).AsTask())).Message);
        Fixture.Field("residentInfrastructure").SetValue(f.Resources, Group(f.Marker));
        Assert.Equal("BACKTEST.RESOURCES.FROZEN_FINANCIAL_SEED_REQUIRED", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            f.Resources.PrepareRunSnapshotAsync(Run(), default).AsTask())).Message);
        Assert.False(Directory.Exists(Path.Combine(f.Root, "resident-infrastructure")));
    }

    [Fact]
    public async Task Interrupted_group_start_is_retained_without_reprovisioning_nats()
    {
        var f = new Fixture(); f.Ready();
        var directory = Path.Combine(f.Root, "resident-infrastructure"); Directory.CreateDirectory(directory);
        var intent = Path.Combine(directory, "infrastructure-intent.json"); File.WriteAllText(intent, "retained original intent");
        Assert.Equal("BACKTEST.RESOURCES.RESIDENT_INFRASTRUCTURE_RECOVERY_PENDING", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            f.Resources.PrepareResidentInfrastructureAsync(default))).Message);
        Assert.Equal("retained original intent", File.ReadAllText(intent)); Assert.Single(Directory.GetFiles(directory));
        Assert.Equal("fixture only", File.ReadAllText(Path.Combine(f.Root, "nats.conf")));
    }

    sealed class Fixture
    {
        public readonly string Root = Path.Combine(@"D:\IFM\Backtesting\ResidentRuntime-v1\group-resources-tests\fixtures", Guid.NewGuid().ToString("N"));
        public readonly BacktestingResidentFinancialResources Resources;
        public string Marker => "IFM.Backtesting.ResidentHost.v1|fixture|" + Path.GetFullPath(Root);
        public Fixture()
        {
            Directory.CreateDirectory(Root); File.WriteAllText(Path.Combine(Root, "nats.conf"), "fixture only");
            var profile = new BacktestingResidentFinancialResources.Profile("fixture", Root, "ifm_bt_fixture", "unused", "unused", "unused",
                new('a', 64), "unused", new('b', 64), "unused", new('c', 64), Path.Combine(Root, "nats.conf"), new('d', 64), "fixture-server");
            Resources = (BacktestingResidentFinancialResources)typeof(BacktestingResidentFinancialResources)
                .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single().Invoke([profile, "unused", "unused", "unused"]);
        }
        public void Ready() { Field("initialized").SetValue(Resources, true); Field("setup").SetValue(Resources, Setup()); }
        public static FieldInfo Field(string name) => typeof(BacktestingResidentFinancialResources).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
    }
}
