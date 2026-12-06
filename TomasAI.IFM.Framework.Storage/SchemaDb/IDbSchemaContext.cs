namespace TomasAI.IFM.Framework.Storage.SchemaDb;

/// <summary>
/// Manages database objects for one configured storage context.
/// </summary>
public interface IDbSchemaContext
{
    IReadOnlyList<string> ManagedObjects { get; }
    /// <summary>Gets the actual table names from resolved checked-in schema definitions, including generated catalog tables.</summary>
    IReadOnlyList<string> ManagedTables { get; }
    /// <summary>ValidateTablesAsync typed persistence operation.</summary>
/// <param name="cancellationToken">The supplied cancellationToken.</param>
/// <returns>The persistence operation result.</returns>
Task<int> ValidateTablesAsync(CancellationToken cancellationToken = default);
    /// <summary>CreateAllAsync typed persistence operation.</summary>
/// <returns>The persistence operation result.</returns>
Task CreateAllAsync();
    /// <summary>DropAllAsync typed persistence operation.</summary>
/// <returns>The persistence operation result.</returns>
Task DropAllAsync();
}
