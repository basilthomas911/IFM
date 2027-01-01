using System.Collections.Frozen;
namespace TomasAI.IFM.Shared.Workloads;

/// <summary>Explicit application workload selection. Analytics remain ordinary; this selects tradable instruments and owners.</summary>
public sealed record TradingWorkloadPolicy
{
    public const string ConfigurationKey="TradingWorkload:Profile";
    public const string FullProfile="FullTrading.v1";
    public const string DailyFuturesProfile="DailyFutures.v1";
    public const string EsOnlyProfile="EsOnly.v1";
    public static TradingWorkloadPolicy Full {get;}=new(FullProfile);
    public static TradingWorkloadPolicy DailyFutures {get;}=new(DailyFuturesProfile);
    public static TradingWorkloadPolicy EsOnly {get;}=new(EsOnlyProfile);
    public string Profile{get;}
    public bool IncludesOptions=>Profile==FullProfile;
    public bool IsEsOnly=>Profile==EsOnlyProfile;
    public bool IncludesVx=>!IsEsOnly;
    public IReadOnlyList<string> FuturesRoots=>IncludesVx?EsAndVxRoots:EsRoots;
    static readonly IReadOnlyList<string> EsRoots=Array.AsReadOnly(new[]{"ES"});
    static readonly IReadOnlyList<string> EsAndVxRoots=Array.AsReadOnly(new[]{"ES","VX"});
    public bool IncludesFuturesRoot(string root)=>FuturesRoots.Contains(root,StringComparer.OrdinalIgnoreCase);
    TradingWorkloadPolicy(string profile)=>Profile=profile;
    public static TradingWorkloadPolicy Parse(string? profile)=>profile switch
    {
        null or "" or FullProfile=>Full,
        DailyFuturesProfile=>DailyFutures,
        EsOnlyProfile=>EsOnly,
        _=>throw new ArgumentException("Unknown explicit trading workload profile.",nameof(profile))
    };
    public bool RunsService(string name)=>(IncludesOptions||!OptionServices.Contains(name))
        &&(IncludesVx||!VxServices.Contains(name))
        &&(!IsEsOnly||name!="InstrumentDefinitionMaintenance");
    public static IReadOnlySet<string> VxServices {get;}=new[]{"VxBootstrapPriceService"}.ToFrozenSet(StringComparer.Ordinal);
    public static IReadOnlySet<string> OptionServices {get;}=new[]
    {
        "OptionChainBackgroundUpdater","DevelopmentOptionChainParameterSeeder","LiveOptionChainIvCollector",
        "OptionPricingReferenceMaintenance","EsOptionPremiumMaintenance",
        "OptionPipelineRecoveryHostedService","OptionFeedRecoveryNotificationService",
        "IronCondorAutomaticExitWorker","OptionContractExpiryCalendarStartupService","OptionRecoveryLiveVerificationService"
    }.ToFrozenSet(StringComparer.Ordinal);
}
