using TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.UnitTests;
public sealed class LegacyDatabaseExportGuardsTests
{
    [Theory][InlineData("Host=127.0.0.1;Port=5432;Database=ifm_backtest_control")][InlineData("Host=127.0.0.1;Port=17432;Database=ifm_application_development")][InlineData("Host=192.0.2.1;Port=17432;Database=ifm_backtest_control")]
    public async Task Foreign_or_development_connection_is_rejected_before_any_network_or_database_access(string connection)
    {await Assert.ThrowsAsync<InvalidOperationException>(()=>LegacyControlReadOnlyDatabaseExport.ExportAsync(connection,"fixture-original-owner",CancellationToken.None));}
}
