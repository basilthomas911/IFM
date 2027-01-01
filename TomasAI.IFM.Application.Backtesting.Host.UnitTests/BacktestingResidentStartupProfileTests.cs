using TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Startup profile and empty-owner lifetime guards only; no resource or financial initialization.</summary>
public sealed class BacktestingResidentStartupProfileTests
{
    [Fact]
    public void Default_profile_keeps_normal_durable_queue_settings_without_background_target_ambiguity()
    {
        BacktestingResidentFinancialStartup.RequireSupportedResidentProjectors(new Dictionary<string, string?>());
        BacktestingResidentFinancialStartup.RequireSupportedResidentProjectors(new Dictionary<string, string?>
        {
            ["EventProjectorReliability:TransactionalOutboxEnabled"] = "false",
            ["EventProjectorReliability:BacklogMetricsPollingEnabled"] = "false",
            ["EventProjectorReliability:FencedExecutionEnabled"] = "true",
            ["EventProjectorReliability:BoundedRecoveryEnabled"] = "true"
        });
    }
    [Theory]
    [InlineData("TransactionalOutboxEnabled")]
    [InlineData("BacklogMetricsPollingEnabled")]
    public void Unsupported_global_background_profile_is_refused_without_silently_rewriting_it(string name)
    {
        var values = new Dictionary<string, string?> { ["EventProjectorReliability:" + name] = "true" };
        var error = Assert.Throws<InvalidOperationException>(() => BacktestingResidentFinancialStartup.RequireSupportedResidentProjectors(values));
        Assert.Equal("BACKTEST.RESIDENT.GLOBAL_PROJECTOR_BACKGROUND_SCOPE_UNSUPPORTED:" + name, error.Message);
        Assert.Equal("true", values["EventProjectorReliability:" + name]);
    }
    [Theory]
    [InlineData("TransactionalOutboxEnabled")]
    [InlineData("BacklogMetricsPollingEnabled")]
    public void Invalid_profile_flag_is_explicit_and_not_treated_as_disabled(string name)
    {
        var values = new Dictionary<string, string?> { ["EventProjectorReliability:" + name] = "not-a-boolean" };
        Assert.Equal("BACKTEST.RESIDENT.PROJECTOR_PROFILE_FLAG_INVALID:" + name,
            Assert.Throws<InvalidDataException>(() => BacktestingResidentFinancialStartup.RequireSupportedResidentProjectors(values)).Message);
    }
    [Fact]
    public async Task Empty_startup_owner_can_be_joined_once_and_never_admits_a_run_after_stop()
    {
        var startup = new BacktestingResidentFinancialStartup(null!, true, null!);
        await startup.DisposeAsync(); await startup.DisposeAsync();
        var error = Assert.Throws<BacktestingControlFailure>(() => startup.CreateAsync(null!, null!, null!, default));
        Assert.Equal("BACKTEST.RESIDENT.APPLICATION_STOPPING", error.Message);
    }
}
