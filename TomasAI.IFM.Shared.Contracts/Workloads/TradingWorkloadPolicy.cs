using System.Collections.Frozen;
namespace TomasAI.IFM.Shared.Workloads;

/// <summary>Explicit application workload selection. Analytics remain ordinary; this selects tradable instruments and owners.</summary>
public sealed record TradingWorkloadPolicy
{
    public const string ConfigurationKey="TradingWorkload:Profile";
    public const string FullProfile="FullTrading.v1";
    public const string DailyFuturesProfile="DailyFutures.v1";
    public static TradingWorkloadPolicy Full {get;}=new(FullProfile);
    public static TradingWorkloadPolicy DailyFutures {get;}=new(DailyFuturesProfile);
    public string Profile{get;}
    public bool IncludesOptions=>Profile==FullProfile;
    TradingWorkloadPolicy(string profile)=>Profile=profile;
    public static TradingWorkloadPolicy Parse(string? profile)=>profile switch
    {
        null or "" or FullProfile=>Full,
        DailyFuturesProfile=>DailyFutures,
        _=>throw new ArgumentException("Unknown explicit trading workload profile.",nameof(profile))
    };
    public bool RunsService(string name)=>IncludesOptions||!OptionServices.Contains(name);
    public static IReadOnlySet<string> OptionServices {get;}=new[]
    {
        "OptionChainBackgroundUpdater","DevelopmentOptionChainParameterSeeder","LiveOptionChainIvCollector",
        "OptionPricingReferenceMaintenance","EsOptionPremiumMaintenance",
        "OptionPipelineRecoveryHostedService","OptionFeedRecoveryNotificationService",
        "IronCondorAutomaticExitWorker","OptionContractExpiryCalendarStartupService","OptionRecoveryLiveVerificationService"
    }.ToFrozenSet(StringComparer.Ordinal);
}
