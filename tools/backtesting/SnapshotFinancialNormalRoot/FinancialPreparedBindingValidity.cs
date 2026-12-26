namespace Ifm.SnapshotFinancialNormalRoot;

/// <summary>Finite startup-only request interval. This does not extend any published retirement.</summary>
public static class FinancialPreparedBindingValidity
{
    public static DateTime RequestEnd(long lastLoadedAvailableNs,DateTime frozenAtUtc,DateTime flattenUtc)
    {
        if(lastLoadedAvailableNs<=0||frozenAtUtc.Kind!=DateTimeKind.Utc||flattenUtc.Kind!=DateTimeKind.Utc||
            flattenUtc<=frozenAtUtc||flattenUtc-frozenAtUtc>TimeSpan.FromDays(1))
            throw new InvalidDataException("FINANCIAL.MEMORY.FINITE_SESSION_BINDING_INTERVAL_REQUIRED");
        // Bindings expire exclusively. The next representable UTC tick includes the last loaded observation.
        var end=DateTime.UnixEpoch.AddTicks(checked(lastLoadedAvailableNs/100+1));
        if(end<=frozenAtUtc||end>flattenUtc)throw new InvalidDataException("FINANCIAL.MEMORY.LOADED_WAVE_END_OUTSIDE_SESSION");
        return end;
    }
}
