namespace TomasAI.IFM.Framework.Storage.SchemaDb;

public sealed record SchemaObjectDefinition(
    string Name,
    string CreateStatement,
    string DropStatement,
    IReadOnlyCollection<string>? AlreadyAppliedErrorFragments = null);
