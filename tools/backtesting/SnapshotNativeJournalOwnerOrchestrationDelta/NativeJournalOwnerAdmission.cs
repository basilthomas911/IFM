using Ifm.SnapshotNativeFeedOwner;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
namespace Ifm.SnapshotNativeJournalOwner;
public sealed record NativeJournalOwnerAdmission(string Schema,bool RootAdmitted,bool SourceJournalComponentQualified,
 string Profile,string RequestSha256,bool FinancialExecutionPermitted,string NativeHistoryInitialization="Unspecified");
public static class NativeJournalOwnerGuards
{
 public static void Require(NativeFeedOwnedRequest r,AttemptSupervisor owner,CaseAccessSession access,
  ReplayTimeProvider clock,ReplayCausalBarrier barrier,NativeJournalOwnerAdmission admission,string requestSha256)
 {
  owner.RequireAdmission();
  if(admission.Schema!="IFM.SP16.NativeSourceJournalAdmission.v1"||!admission.RootAdmitted||!admission.SourceJournalComponentQualified||
   admission.Profile!="NativeSourceJournalOnly"||admission.RequestSha256!=requestSha256||admission.FinancialExecutionPermitted||admission.NativeHistoryInitialization!=OwnedNativeJournalSourceSession.EmptyHistoryMode)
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

