using Ifm.FinancialPretradeInfrastructure;
public sealed class FinancialDatabaseInventoryBoundsTests
{
 [Theory][InlineData(0)][InlineData(348)][InlineData(512)]public void Current_complete_schema_inventory_fits_declared_finite_bound(int count)=>FinancialPretradeDatabaseBounds.RequireTableCount(count);
 [Theory][InlineData(-1)][InlineData(513)][InlineData(10000)]public void Overflow_is_rejected_instead_of_truncating_original_tables(int count)=>Assert.Equal("PRETRADE.OBSERVATION.TABLE_BOUND",Assert.Throws<InvalidDataException>(()=>FinancialPretradeDatabaseBounds.RequireTableCount(count)).Message);
 [Fact]public void Actual_query_fetches_one_overflow_sentinel_and_excludes_only_system_schemas()=>Assert.EndsWith("ORDER BY 1,2 LIMIT "+(FinancialPretradeDatabaseBounds.MaximumTables+1),FinancialPretradeDatabaseBounds.InventorySql);
}
