namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Cold admission for retained one-contract routes. Explicit capital profiles
/// use the quantity-aware snapshot route; no legacy path silently downgrades them.</summary>
public static class EsDailyLegacyRouteAdmission
{
    public const string UnsupportedReason = "ES_DAILY.LEGACY_ROUTE.EXPLICIT_CAPITAL_PROFILE_UNSUPPORTED";

    public static bool Supports(string? capitalPolicyVersion, int maximumContracts = 1)
        => capitalPolicyVersion is null && maximumContracts == 1;

    public static void Require(string? capitalPolicyVersion, int maximumContracts = 1)
    {
        if (!Supports(capitalPolicyVersion, maximumContracts))
            throw new InvalidDataException(UnsupportedReason);
    }
}
