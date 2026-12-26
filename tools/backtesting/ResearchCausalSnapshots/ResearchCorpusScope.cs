using System.Security.Cryptography;
using System.Text.Json;
namespace Ifm.ResearchCausalSnapshots;
public sealed record ResearchPinnedInput(string Path,long Bytes,string Sha256);
/// <summary>Explicit source/clock selection; no saved trade, candidate or expected outcome.</summary>
public sealed record ResearchCorpusScope(int Version,string CorpusId,DateOnly ValueDate,string Contract,string TradesSha256,string WarmupSha256,long CaptureStartNs,long CaptureEndExclusiveNs,long MaximumSourceRows,int MaximumGroups,string AvailabilityRule="max(event_ns,receive_ns)+1000000",string CompletedBarRule="completed5minute.EndNs+1000000000",string ExchangeTimezone="America/New_York",ResearchPinnedInput? TimingDefinition=null,string? VolumeSha256=null,ResearchPinnedInput? SignalCreationModel=null)
{
 public void Validate()
 {
  bool Hash(string h)=>h is{Length:64}&&h.All(char.IsAsciiHexDigitLower);
  if(VolumeSha256 is not null&&!Hash(VolumeSha256))throw new InvalidDataException("RESEARCH.CORPUS.VOLUME_SOURCE_HASH_REQUIRED");
  if(Version!=1||string.IsNullOrWhiteSpace(CorpusId)||ValueDate.Year<1971||Contract is not{Length:10}||!Contract.StartsWith("ES",StringComparison.Ordinal)||!DateOnly.TryParseExact(Contract[2..],"yyyyMMdd",out _)||!Hash(TradesSha256)||!Hash(WarmupSha256)||CaptureStartNs<=0||CaptureEndExclusiveNs<=CaptureStartNs||CaptureEndExclusiveNs-CaptureStartNs>86400000000000L||MaximumSourceRows is<1 or>100_000_000||MaximumGroups is<1 or>100_000||AvailabilityRule is not ("max(event_ns,receive_ns)+1000000" or "event_ns")||AvailabilityRule=="event_ns"&&TimingDefinition is null||CompletedBarRule!="completed5minute.EndNs+1000000000"||ExchangeTimezone!="America/New_York")throw new InvalidDataException("RESEARCH.CORPUS.EXPLICIT_PINNED_SCOPE_REQUIRED");
  var tz=TimeZoneInfo.FindSystemTimeZoneById(ExchangeTimezone);if(DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(CausalIndicators.Utc(CaptureStartNs),tz))!=ValueDate||DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(CausalIndicators.Utc(CaptureEndExclusiveNs-1),tz))!=ValueDate)throw new InvalidDataException("RESEARCH.CORPUS.CAPTURE_SESSION_DATE_CONFLICT");
 }
 public long AvailableNs(long eventNs,long receiveNs)=>AvailabilityRule=="event_ns"?eventNs:checked(Math.Max(eventNs,receiveNs)+1_000_000);
 public string AvailabilityModelId=>AvailabilityRule=="event_ns"?"LegacyResearchCompatibility.RawEventTime":"ProviderReceivePlusOneMillisecond";
 public static byte[] ReadPinned(ResearchPinnedInput pin,long maximumBytes)
 {
  if(!Path.IsPathFullyQualified(pin.Path)||pin.Bytes<1||pin.Bytes>maximumBytes||pin.Sha256 is not{Length:64}||!pin.Sha256.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("RESEARCH.CORPUS.FILE_PIN_REQUIRED");using var f=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);if(f.Length!=pin.Bytes)throw new InvalidDataException("RESEARCH.CORPUS.FILE_LENGTH");var bytes=new byte[checked((int)pin.Bytes)];f.ReadExactly(bytes);if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=pin.Sha256)throw new InvalidDataException("RESEARCH.CORPUS.FILE_HASH");return bytes;
 }
 public static ResearchCorpusScope Read(ResearchPinnedInput pin){var r=JsonSerializer.Deserialize<ResearchCorpusScope>(ReadPinned(pin,1_048_576),new JsonSerializerOptions{PropertyNameCaseInsensitive=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true})??throw new InvalidDataException("RESEARCH.CORPUS.SCOPE_REQUIRED");r.Validate();return r;}
}
