using System.Collections.Immutable;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace IFM.Qualification.EsDailyLiveSource;
public sealed record LivePreparationArtifact(string Path,string Sha256,string OwningSource,string CaptureIdentity);
public sealed record LiveCurrentInstrumentReference(string Contract,string RawSymbol,ushort PublisherId,uint InstrumentId,DateOnly SessionDate,long CapturedAtNs,string OwningSource,string OriginalIdentity);
public readonly record struct LivePrefixTrade(long Ordinal,long EventNs,long ReceiveNs,long SourceSequence,decimal Price,long Size,Guid SourceIdentity,int CohortIndex,bool VerifiedEpochStart=false);
public sealed record LivePrefixCohort(EsDailyFrozenInputs Inputs,long AvailableNs);
public sealed record LiveRawTradeTail(long EventNs,long ReceiveNs,long Sequence,ushort PublisherId,uint InstrumentId,decimal Price,long Size);
public sealed record LiveSessionPreparationManifest(string Version,string Contract,string RawSymbol,ushort PublisherId,uint InstrumentId,DateOnly SessionDate,Guid Epoch,Guid Scope,string Namespace,string EvaluationScope,long CapturedAtNs,long ValidUntilNs,LivePreparationArtifact CurrentReference,ImmutableArray<LivePreparationArtifact> Templates,LivePreparationArtifact Auxiliary,ImmutableArray<LivePreparationArtifact> PrefixCommandChunks,ImmutableArray<LivePreparationArtifact> EmaPublications,ImmutableArray<LivePreparationArtifact> AtrPublications,LivePreparationArtifact FrozenInputs,LivePreparationArtifact PrefixCohorts)
 {public LivePreparationArtifact? Bootstrap{get;init;}public LivePreparationArtifact? ExchangeCalendar{get;init;}}
public sealed partial class LivePreparedSession
{
 public const string Version="IFM.IN04.LiveSessionPreparation.MessagePack.v2";
 public LiveSessionPreparationManifest Manifest{get;}
 public string Contract=>Manifest.Contract;public string RawSymbol=>Manifest.RawSymbol;public ushort PublisherId=>Manifest.PublisherId;public uint InstrumentId=>Manifest.InstrumentId;
 public DateOnly SessionDate=>Manifest.SessionDate;public Guid Epoch=>Manifest.Epoch;public Guid Scope=>Manifest.Scope;public string Namespace=>Manifest.Namespace;public string EvaluationScope=>Manifest.EvaluationScope;
 public ImmutableArray<EsDailyStrategySnapshot> Templates{get;}public EsDailySnapshotAuxiliaryPublication Auxiliary{get;}
 public ImmutableArray<LivePrefixTrade> PrefixTrades{get;}public ImmutableArray<LivePrefixCohort> PrefixCohorts{get;}
 public IEnumerable<GenerateFuturesItiSignalCommand> WarmupCommands=>PrefixTrades.Select(CreatePrefixCommand);
 public LiveRawTradeTail PrefixTail=>new(PrefixTrades[^1].EventNs,PrefixTrades[^1].ReceiveNs,PrefixTrades[^1].SourceSequence,PublisherId,InstrumentId,PrefixTrades[^1].Price,PrefixTrades[^1].Size);
 public ImmutableArray<FuturesEmaSourceObservation> EmaPublications{get;}
 public ImmutableArray<FuturesAtrSourceObservation> AtrPublications{get;}public EsDailyFrozenInputs LatestFrozenInputs{get;}public DailyItiAtrThreshold LatestAtr=>LatestFrozenInputs.Atr;
 public bool LiveBoundaryAuthenticated=>false;
 public LiveOwnerBootstrapProvenance? Bootstrap{get;private set;}
 public TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar Calendar{get;private set;}=new TomasAI.IFM.Application.MarketData.Databento.Historical.CmeFuturesMarketSessionCalendar();
 LivePreparedSession(LiveSessionPreparationManifest m,ImmutableArray<EsDailyStrategySnapshot> t,EsDailySnapshotAuxiliaryPublication a,ImmutableArray<LivePrefixTrade> c,ImmutableArray<LivePrefixCohort> cohorts,ImmutableArray<FuturesEmaSourceObservation> e,ImmutableArray<FuturesAtrSourceObservation> atr,EsDailyFrozenInputs f){Manifest=m;Templates=t;Auxiliary=a;PrefixTrades=c;PrefixCohorts=cohorts;EmaPublications=e;AtrPublications=atr;LatestFrozenInputs=f;}
}


