using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Source initialization only: retain every raw update, but do not invent an initial native threshold before its causal input exists.</summary>
public sealed class EsDailyCausalNativeBootstrapGate(IEsDailyNativeDetector detector)
{
 public const string Policy="ES.Daily.CausalNativeBootstrap.v1";
 readonly IEsDailyNativeDetector initializedOnly=new InitializedOnly(detector);
 public IEsDailyNativeDetector At(bool thresholdInputAvailable)=>thresholdInputAvailable?detector:initializedOnly;
 sealed class InitializedOnly(IEsDailyNativeDetector detector):IEsDailyNativeDetector
 {
  public string Policy=>detector.Policy;
  public FuturesItiSignalV2ReadModel? Advance(string contract,DateOnly date,DateTime atUtc,double price,double threshold,FuturesItiSignalV2ReadModel? previous)=>previous is null?null:detector.Advance(contract,date,atUtc,price,threshold,previous);
 }
}

