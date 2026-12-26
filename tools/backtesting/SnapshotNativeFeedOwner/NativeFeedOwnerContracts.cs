using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using Ifm.SnapshotNativeFeedDriver;
namespace Ifm.SnapshotNativeFeedOwner;

public sealed record NativeFeedOwnedRequest(Guid RunId,long Generation,long ControllerEpoch,Guid NativeEpoch,
 string SubmittedRequestSha256,string CaseSha256,ReplayLocalFile Executable,ReplayLocalFile Archive,string Dataset,
 string MutableDirectory,NativeFeedSourceBinding Source,DateTimeOffset InitialUtc,DateTimeOffset BusinessStartUtc,
 DateTimeOffset EndExclusiveUtc,long MaximumArchiveBytes,int MaximumPrefixFrames,int MaximumBusinessFrames,
 string ProviderSymbol,ReplayLocalFile OriginalDefinitions,ReplayDefinitionSource PreparedDefinitions,long PublishedMaximumQuoteAgeTicks);
public sealed record NativeFeedOwnerAdmission(string Schema,bool RootAdmitted,bool BootstrapQualified,
 string Profile,string RequestSha256,bool FinancialExecutionPermitted);
public sealed record NativeFeedArchiveObservation(string Path,long Bytes,string Sha256,int PrefixFrames,int BusinessFrames,
 ulong FirstOriginalOrdinal,ulong LastOriginalOrdinal,long FirstAvailabilityNs,long LastAvailabilityNs);
public sealed record NativeFeedOwnedResult(string Scope,NativeFeedArchiveObservation Archive,
 NativeFeedPreparationReceipt Preparation,NativeFeedDriverReceipt Driver,int ActualNativeProcessId,
 string NativeExecutableSha256,Guid NativeEpoch,NativeFeedDefinitionObservation Definitions,bool FullFeedIntegrationQualified);
public sealed record NativeFeedDefinitionObservation(ReplayLocalFile Original,ReplayDefinitionSource Prepared,int OriginalRows,
 int FutureRows,string CanonicalContract,uint Instrument,ushort Publisher,long TickNanounits,decimal Multiplier,decimal TickSize);

/// <summary>Pure pre-effect identity checks; an original physical owner is supplied, never created here.</summary>
public static class NativeFeedOwnerGuards
{
 public static void Require(NativeFeedOwnedRequest r,AttemptSupervisor owner,CaseAccessSession access,
  ReplayTimeProvider clock,ReplayCausalBarrier barrier,NativeFeedOwnerAdmission admission,string requestSha256)
 {
  owner.RequireAdmission();
  if(admission.Schema!="IFM.SP16.NativeOwnedFeedAdmission.v1"||!admission.RootAdmitted||!admission.BootstrapQualified||
   admission.Profile!="FeedIntegration"||admission.RequestSha256!=requestSha256||admission.FinancialExecutionPermitted)
   throw new InvalidDataException("FEED.OWNER.NOT_ADMITTED_NONFINANCIAL_PROFILE");
  var id=owner.Identity;var subject=access.Subject;
  if(r.RunId==Guid.Empty||r.Generation<=0||r.ControllerEpoch<=0||r.NativeEpoch==Guid.Empty||
   id.RunId!=r.RunId||id.Generation!=r.Generation||id.SubmittedRequestSha256!=r.SubmittedRequestSha256||
   subject.RunId!=r.RunId||subject.Generation!=r.Generation||subject.ControllerEpoch!=r.ControllerEpoch||
   subject.SubmittedRequestSha256!=r.SubmittedRequestSha256||subject.ResolvedCaseSha256!=r.CaseSha256||
   clock.Identity.RunId!=r.RunId||clock.Identity.Generation!=r.Generation||clock.Identity!=barrier.Identity||clock.WorkerGenerationId!=r.NativeEpoch)
   throw new InvalidDataException("FEED.OWNER.ORIGINAL_IDENTITY_REQUIRED");
  if(r.Dataset!="GLBX.MDP3"||r.InitialUtc.Offset!=TimeSpan.Zero||r.BusinessStartUtc.Offset!=TimeSpan.Zero||r.EndExclusiveUtc.Offset!=TimeSpan.Zero||
   r.InitialUtc>=r.BusinessStartUtc||r.BusinessStartUtc>=r.EndExclusiveUtc||clock.GetUtcNow()!=r.InitialUtc||
   r.MaximumPrefixFrames is <1 or >4096||r.MaximumBusinessFrames is <1 or >4096||
   r.Source.MaximumFrames<r.MaximumBusinessFrames||r.MaximumArchiveBytes is <8 or >2147483648L||r.Archive.Bytes>r.MaximumArchiveBytes||r.PublishedMaximumQuoteAgeTicks<=0||
   !Path.IsPathFullyQualified(r.MutableDirectory)||!System.IO.Directory.Exists(r.MutableDirectory))
   throw new InvalidDataException("FEED.OWNER.BOUNDED_SOURCE_REQUIRED");
  var s=r.Source;
  if(s.SourceId!="ES.MBP10"||s.Source==0||s.Instrument==0||s.Publisher==0||s.ValueDate==default||s.TickNanounits<=0||
   s.Contract is not{Length:10}||!s.Contract.StartsWith("ES",StringComparison.Ordinal)||!DateOnly.TryParseExact(s.Contract[2..],"yyyyMMdd",out _)||
   s.MaximumFrames is <1 or >4096||s.MaximumTimerCallbacks is <1 or >1024||s.PhysicalStallMilliseconds is <1 or >30000||r.Executable.Bytes>134217728)
   throw new InvalidDataException("FEED.OWNER.EXACT_ES_SOURCE_REQUIRED");
  if(r.ProviderSymbol is not{Length:>0 and <=128}||r.PreparedDefinitions.Dataset!=r.Dataset||r.PreparedDefinitions.SourceSha256!=r.OriginalDefinitions.Sha256||
   r.PreparedDefinitions.PreparedLength is <8 or >67108864||!Path.IsPathFullyQualified(r.PreparedDefinitions.PreparedPath)||
   r.PreparedDefinitions.PreparedSha256 is not{Length:64}||!r.PreparedDefinitions.PreparedSha256.All(char.IsAsciiHexDigitLower))
   throw new InvalidDataException("FEED.OWNER.ORIGINAL_DEFINITION_BINDING_REQUIRED");
  foreach(var file in new[]{r.Executable,r.Archive,r.OriginalDefinitions})
   if(!Path.IsPathFullyQualified(file.Path)||file.Bytes<8||file.Sha256 is not{Length:64}||!file.Sha256.All(char.IsAsciiHexDigitLower))
    throw new InvalidDataException("FEED.OWNER.SOURCE_PIN_REQUIRED");
 }
}
