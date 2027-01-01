using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Storage;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 bool actualSchemasInitialized,actualSchemaInitializationEntered;
 public async Task InitializeActualOwnedSchemasAsync(CancellationToken token)
 {
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);if(actualSchemaInitializationEntered||actualSchemasInitialized)throw new InvalidOperationException("FINANCIAL.ROOT.OWNED_SCHEMA_INITIALIZATION_ONE_SHOT");
  actualSchemaInitializationEntered=true;var db=provider.GetRequiredService<IDbContextFactory>();
  await owner.RunIoAsync(async ct=>{ct.ThrowIfCancellationRequested();await db.EventSourceSchema.CreateAllAsync();await db.SequenceIdSchema.CreateAllAsync();await db.ReferenceSchema.CreateAllAsync();await db.ConfigurationSchema.CreateAllAsync();await db.SecuritiesSchema.CreateAllAsync();await db.PortfolioSchema.CreateAllAsync();await db.TradeSchema.CreateAllAsync();await db.TradePlanSchema.CreateAllAsync();if(preparedFillAtrBinding?.SelectedExitAtrSeed is not null)await db.MarketDataSchema.CreateAllAsync();return true;},token).ConfigureAwait(false);
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);actualSchemasInitialized=true;
 }
}
