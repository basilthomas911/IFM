using System.Collections.Immutable;
using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
namespace Ifm.SnapshotFinancialNativeSession;

public sealed record FinancialNativeBookInitialization(int Version,string Contract,FinancialOwnedSubject Subject,
 string Mode,bool IndicatorReadinessGranted,bool FullFeedIntegrationQualified);
public sealed record FinancialNativePreparedSession(WorkerProcessIdentity ActualProcess,
 FuturesContractV3ReadModel ActualNativeDefinition,NativeFeedDefinitionObservation Definition,
 ImmutableArray<ReplayScheduledInput<ReplayMarketFrame>> OriginalInputs,FinancialNativeBookInitialization Initialization,
 string InitializationAcknowledgment,bool FinancialReadinessInferred=false);

public static class FinancialNativeSessionGuards
{
 public static void Require(FinancialOwnedSubject s,FinancialProtectionNativeRecipe p,NativeFeedOwnedRequest r,long initialNs,string mutableRoot)
 {
  var source=r.Source;
  if(s.RunId==Guid.Empty||s.ControlGeneration<=0||s.ClockGeneration==Guid.Empty||s.SourceJournalEpoch==Guid.Empty||
   p.NativeTradeEpoch==Guid.Empty||!p.ProtectionNativeRequired||p.FullFeedIntegrationRequired||
   p.Subject!=s||r.RunId!=s.RunId||r.Generation!=s.ControlGeneration||r.NativeEpoch!=p.NativeTradeEpoch||p.WorkerGeneration!=s.ClockGeneration||
   p.SourceSession.ScopeId!=s.RunId||p.SourceSession.Contract!=s.Contract||p.SourceSession.CommandStream!=s.SourceSessionId||
   source.Contract!=s.Contract||source.ValueDate!=p.SourceSession.Date||
   r.Executable.Path!=p.NativeExecutable.Path||r.Executable.Bytes!=p.NativeExecutable.Bytes||r.Executable.Sha256!=p.NativeExecutable.Sha256||
   r.Archive.Path!=p.OriginalRawSource.Path||r.Archive.Bytes!=p.OriginalRawSource.Bytes||r.Archive.Sha256!=p.OriginalRawSource.Sha256)
   throw new InvalidDataException("FINANCIAL.NATIVE.SESSION_EXACT_SUBJECT_AND_ORIGINALS_REQUIRED");
  if(r.Dataset!="GLBX.MDP3"||source.SourceId!="ES.MBP10"||source.Source==0||source.Instrument==0||source.Publisher==0||source.TickNanounits<=0||
   r.InitialUtc.Offset!=TimeSpan.Zero||r.BusinessStartUtc.Offset!=TimeSpan.Zero||r.EndExclusiveUtc.Offset!=TimeSpan.Zero||
   r.InitialUtc>=r.BusinessStartUtc||r.BusinessStartUtc>=r.EndExclusiveUtc||initialNs<=0||
   ReplayInputMerge.ClockInstant(initialNs)<r.InitialUtc||ReplayInputMerge.ClockInstant(initialNs)>=r.BusinessStartUtc||
   p.MaximumRawFrames is <1 or >4096||p.RequiredPrefixRawOrdinal==0||p.RequiredPrefixRawOrdinal>(ulong)p.MaximumRawFrames||p.RequiredSignalEventNs<=0||
   source.MaximumFrames<p.MaximumRawFrames||source.MaximumFrames>4096||r.MaximumPrefixFrames is <1 or >4096||r.MaximumBusinessFrames is <1 or >4096||
   r.MaximumArchiveBytes is <8 or >2147483648L||r.Archive.Bytes>r.MaximumArchiveBytes||string.IsNullOrWhiteSpace(r.ProviderSymbol)||
   r.PreparedDefinitions.Dataset!=r.Dataset||r.PreparedDefinitions.SourceSha256!=r.OriginalDefinitions.Sha256)
   throw new InvalidDataException("FINANCIAL.NATIVE.SESSION_ORIGINAL_CLOCK_WINDOW_AND_BOUNDS_REQUIRED");
  WorkerV2Files.Within(mutableRoot,r.MutableDirectory);
 }
 public static void RequireInitialization(FinancialNativeBookInitialization input,FinancialOwnedSubject subject)
 {
  if(input.Version!=1||input.Contract!="FinancialNativeBookInitialization.v1"||input.Subject!=subject||
   input.Mode!="ExplicitEmptyBookHistoryBeforeOriginalPrefix"||input.IndicatorReadinessGranted||input.FullFeedIntegrationQualified)
   throw new InvalidDataException("FINANCIAL.NATIVE.EXPLICIT_BOOK_ONLY_INITIALIZATION_REQUIRED");
 }
 public static void RequireOriginalMarker(FinancialProtectionNativeRecipe recipe,ImmutableArray<ReplayScheduledInput<ReplayMarketFrame>> rows)
 {
  var marker=rows.Where(x=>(ulong)x.SourceOrdinal==recipe.RequiredPrefixRawOrdinal).Take(2).ToArray();
  if(marker.Length!=1||marker[0].EventNs!=recipe.RequiredSignalEventNs||marker[0].Payload.EventNs!=marker[0].EventNs||marker[0].Payload.Ordinal!=recipe.RequiredPrefixRawOrdinal)
   throw new InvalidDataException("FINANCIAL.NATIVE.REQUIRED_SOURCE_MARKER_TIMESTAMP_MISMATCH");
 }
}
