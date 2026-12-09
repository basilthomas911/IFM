using TomasAI.IFM.Application.Storage.PortfolioDb.Schema;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

/// <summary>Initializes the owning event and Portfolio projection schemas on the isolated test connection.</summary>
public sealed class BacktestingFinancialStoreFixture : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        _ = new PortfolioEventStoreFixture();
        await GeneralLedgerPostingIntegrationTests.Transactions().ExecuteAsync(async (db, token) =>
        {
            await db.ExecuteAsync(PortfolioSchemaDb.CreateStatement, [], token);
            return true;
        });
    }
    public Task DisposeAsync() => Task.CompletedTask;
}
