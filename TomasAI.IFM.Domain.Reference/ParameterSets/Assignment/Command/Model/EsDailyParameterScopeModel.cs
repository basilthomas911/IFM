using System.Globalization;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;

/// <summary>Only the complete portfolio bundle is assigned; child versions cannot activate independently.</summary>
public static class EsDailyParameterScopeModel
{
    const string Consumer = "es-daily-portfolio";
    const string Strategy = "ES.Daily.ThreeStrategies.v1";

    public static ParameterAssignmentScope Create(string accountAlias, int fundId, int portfolioId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountAlias);
        if (fundId <= 0 || portfolioId <= 0) throw new ArgumentException("PARAM.ES_DAILY.OWNERSHIP_REQUIRED");
        var role = FormattableString.Invariant($"Portfolio/{fundId}/{portfolioId}");
        var hash = ParameterBinaryFingerprint.Hash((Consumer, accountAlias, role, ParameterSchemaRegistry.EsDailyPortfolioComponent, Strategy, TimeFrameType.Daily));
        return new(Consumer, accountAlias, role, ParameterSchemaRegistry.EsDailyPortfolioComponent, string.Empty, hash)
        { Strategy = Strategy, TargetHorizon = TimeFrameType.Daily };
    }

    public static (string AccountAlias, int FundId, int PortfolioId) Validate(ParameterAssignmentScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var parts = scope.Role.Split('/');
        if (parts.Length != 3 || parts[0] != "Portfolio"
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var fund)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var portfolio)
            || fund <= 0 || portfolio <= 0 || string.IsNullOrWhiteSpace(scope.ConsumerId))
            throw new ArgumentException("PARAM.ES_DAILY.SCOPE_INVALID");
        if (scope != Create(scope.ConsumerId, fund, portfolio))
            throw new ArgumentException("PARAM.ES_DAILY.SCOPE_INVALID");
        return (scope.ConsumerId, fund, portfolio);
    }

    public static Guid AssignmentId(ParameterAssignmentScope scope)
    {
        Validate(scope);
        return new Guid(Convert.FromHexString(scope.ScopeSha256).AsSpan(0, 16));
    }
}
