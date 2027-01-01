using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.Control;

public sealed class BacktestingResidentCompositionTests
{
    static BacktestingHostOptions Options() => new(2, Path.GetFullPath("."), @"E:\IFM\Backtesting",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TomasAI", "IFM", "StackOwnership"),
        "", "", "", "", null, "", "", Path.GetFullPath("control-token"), 15101, [], TimeSpan.Zero,
        TimeSpan.FromSeconds(10), ExecutionProfile: BacktestingHostProfile.Resident);

    [Fact]
    public void Resident_profile_requires_no_legacy_infrastructure_or_worker_configuration()
    {
        var options = Options(); BacktestingHostProfile.Validate(options);
        Assert.True(BacktestingHostProfile.IsResident(options));
    }

    [Theory]
    [InlineData(1, "ResidentInMemory")]
    [InlineData(2, "LegacyWorker")]
    [InlineData(2, "unknown")]
    public void Profiles_are_explicit_and_cannot_silently_fall_through(int version, string profile)
        => Assert.Throws<InvalidDataException>(() => BacktestingHostProfile.Validate(Options() with { Version = version, ExecutionProfile = profile }));

    [Fact]
    public void Legacy_remains_default_and_requires_original_infrastructure_fields()
    {
        var legacy = new BacktestingHostOptions(1,"","","","","","","",null,"","","",15101,[],TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(1));
        Assert.Equal("LegacyWorker", legacy.ExecutionProfile);
        Assert.Throws<InvalidDataException>(() => BacktestingHostProfile.Validate(Options() with { Version=1, ExecutionProfile="LegacyWorker" }));
    }

    [Fact]
    public async Task Resident_composition_has_no_worker_coordinator_or_infrastructure_runtime()
    {
        var services = new ServiceCollection(); BacktestingResidentHost.ConfigureServices(services);
        await using var provider = services.BuildServiceProvider();
        var session = provider.GetRequiredService<BacktestingResidentSession>();
        Assert.Equal("ConfigurationRequired", session.Status().SessionState);
        Assert.False(session.Status().CanStart);
        Assert.Empty(session.Inputs());
        Assert.Null(provider.GetService<BacktestingControlRuntime>());
        Assert.Null(provider.GetService<BacktestingRunSupervisor>());
        Assert.Null(provider.GetService<BacktestingFrozenInputPreparation>());
        Assert.Null(provider.GetService<IBacktestingWorkerProcess>());
        Assert.Null(provider.GetService<BacktestingRunCoordinator>());
    }
}
