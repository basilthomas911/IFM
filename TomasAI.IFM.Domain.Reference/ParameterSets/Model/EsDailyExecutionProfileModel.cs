using System.Globalization;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.Model;

/// <summary>Pure publication validation; runtime readiness and the legacy-route fence are separate mandatory checks.</summary>
public static class EsDailyExecutionProfileModel
{
    public const string StoneXCapitalPolicyVersion="StoneX.Capped15.Buffered.v1";
    public static bool SupportedContractCap(EsDailyPortfolioParameterSet root)=>root.ContractCapitalPolicyVersion is null?root.MaximumContracts==1:
        root.ContractCapitalPolicyVersion==StoneXCapitalPolicyVersion && root.Environment==TomasAI.IFM.Domain.Trade.Shared.BrokerEnvironment.Emulator && root.MaximumContracts is >=1 and <=15;
    public static string ManifestHash(EsDailyPortfolioParameterSet root) { var original=new
    {
        root.Scope, root.AccountAlias, root.PortfolioId, root.FundId, root.MaximumContracts, root.Environment, root.DetectorPolicy,
        Strategies = root.Strategies.OrderBy(x => x.SetId).ThenBy(x => x.Version).ToArray(), root.Filter, root.Guard
    };
        return root.ContractCapitalPolicyVersion is null?FinancialCanonicalHash.Compute(original):FinancialCanonicalHash.Compute(new{BaseManifest=original,root.ContractCapitalPolicyVersion});
    }

    public static ParameterValidationIssue[] Validate(EsDailyPortfolioParameterSet root)
    {
        if (root.SingleActorExecution is not { } profile) return [];
        var errors = new List<ParameterValidationIssue>();
        void Require(bool valid, string path, string reason)
        { if (!valid) errors.Add(new("PARAM.ES_DAILY.EXECUTION_PROFILE_INVALID", "SingleActorExecution." + path, reason)); }
        Require(profile.Version == 1 && profile.AcknowledgmentContractVersion == 1 && profile.RecoveryContractVersion == 1,
            "Version", "Qualified submission and recovery contract v1 required");
        Require(profile.IdentifierBlocksPerPool is >= 2 and <= 64 && profile.IdentifierLowWatermark > 0 &&
            profile.IdentifierLowWatermark <= (profile.IdentifierBlocksPerPool - 1) * 100,
            "Identifiers", "Existing 100-ID blocks require bounded exclusive pools and one standby block");
        Require(profile.SourceOutputSlots is >= 8 and <= 256 && profile.MaximumConsumedIntents is >= 2 and <= 4096,
            "Output", "Bounded output must include protected closing resources and bounded intent history");
        Require(profile.MaximumEvidenceAgeMilliseconds is > 0 and <= 2000 && profile.AcknowledgmentSoftDeadlineMilliseconds > 0 &&
            profile.OwnerStallDeadlineSeconds is > 0 and <= 60 &&
            profile.AcknowledgmentSoftDeadlineMilliseconds < profile.OwnerStallDeadlineSeconds * 1000 &&
            profile.ShutdownDeadlineSeconds is > 0 and <= 60 && profile.BrokerRecoveryMaximumRecords is > 0 and <= 1_000_000,
            "Deadlines", "Explicit bounded freshness, physical-call deadlines and recovery coverage required");
        Require(profile.GateToBrokerOptimizationTargetMicroseconds == 250, "OptimizationTarget", "Retain the nonblocking 250 microsecond optimization target");
        if (profile.Enabled)
        {
            Require(root.Enabled && root.Strategies is { Length: 4 } && root.Strategies.Select(x => x.SetId).Distinct().Count() == 4,
                "Strategies", "An enabled parent and all four exact strategy versions are required");
            Require(profile.GrantId != Guid.Empty && profile.OwnerGeneration != Guid.Empty && profile.MinimumGrantRevision > 0 &&
                profile.PublishedPolicySourceEventId > 0, "Authority", "Explicit committed grant and published-policy source references required");
            Require(profile.ExactContract is { Length: 10 } contract && contract.StartsWith("ES", StringComparison.Ordinal) &&
                DateOnly.TryParseExact(contract.AsSpan(2), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                "Contract", "An exact qualified ES expiry is required; no continuous or rolled symbol");
            Require(root.Strategies is not null && profile.PolicyManifestHash == ManifestHash(root), "PolicyManifest", "Manifest must bind the exact ownership, strategies, filter and guard");
        }
        return errors.ToArray();
    }
}
