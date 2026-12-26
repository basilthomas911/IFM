using System.Collections.Immutable;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed record EsDailySourceIndicatorPresence(bool Ema20,bool Ema50,bool Ema200,bool Atr14);

/// <summary>
/// Explicitly prepared source-kernel progress at an original archive cut. Contains no workflow
/// decisions, consumption claims, capacity, positions, orders or financial authority. Wave progress
/// is the existing capture-only calculator's source progress, not a strategy decision.
/// </summary>
public sealed record EsDailyHistoricalNativeSourceSeed
{
 public int Version{get;init;}=1;
 public DateOnly SessionDate{get;init;}
 public string Contract{get;init;}="";
 public DateTime RthOpenUtc{get;init;}
 public DateTime FlattenUtc{get;init;}
 public long LastSessionOrdinal{get;init;}
 public long LastOriginalSourceOrdinal{get;init;}
 public long LastEventNs{get;init;}
 public decimal LastPrice{get;init;}
 public FuturesItiSignalV2ReadModel? BullNative{get;init;}
 public FuturesItiSignalV2ReadModel? BearNative{get;init;}
 public EsDailyWaveCheckpoint? BullWave{get;init;}
 public EsDailyWaveCheckpoint? BearWave{get;init;}
 public bool HasPrecedingDownDc{get;init;}
 public decimal DownDcPathLow{get;init;}
 public double VariationFromDownLow{get;init;}
 public decimal? RthFirstPrice{get;init;}
 public double RthPriceVolume{get;init;}
 public double RthVolume{get;init;}
 public long? PressureFirstSourceEndNs{get;init;}
 public ImmutableArray<EsDailyPressureBar> PressureBars{get;init;}=[];
 public long UnfinishedSecondNs{get;init;}
 public double UnfinishedSecondClose{get;init;}
 public double UnfinishedSecondVolume{get;init;}
 public bool SourcePrefixComplete{get;init;}
 public bool SourceInputsIncomplete{get;init;}
 public EsDailySourceIndicatorPresence? BullPresence{get;init;}
 public EsDailySourceIndicatorPresence? BearPresence{get;init;}
}
