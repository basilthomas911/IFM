namespace TomasAI.IFM.Shared.EventSourcing;

/// <summary>
/// Opts a command into binary audit compatibility for an explicitly known appended
/// field suffix. The command must verify that every absent field has its historical
/// default. Every stored field remains byte-exact and the complete retry identity
/// must still match. This does not permit unaudited legacy JSON retries.
/// </summary>
public interface ICommandRetryDefaultSuffix : ICommandRetryIdentity
{
    bool HasDefaultAppendedFields(int storedFieldCount, int currentFieldCount);
}
