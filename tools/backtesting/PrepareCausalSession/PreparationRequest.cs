using System.Globalization;
namespace Ifm.ResearchCausalSnapshots;
public sealed record PreparationRequest(DateOnly SessionDate,string Contract,string RawTradesPath,string PriorCompletedBarsPath,string OutputDirectory,string SourceId,TimeOnly WindowStartEt,TimeOnly WindowEndEt,TimeOnly FlattenTimeEt,string? TemplatePayloadPath=null,string? TemplateConfigurationPath=null,string? QuoteSourcePath=null,string? ReadinessModelPath=null,string? PreparedCausalSourcePath=null)
{
 public const string Zone="America/New_York";
 public long OpenNs=>Ns(SessionDate,new(9,30));
 public long StartNs=>Ns(SessionDate,WindowStartEt);
 public long EndNs=>Ns(SessionDate,WindowEndEt);
 public long FlattenNs=>Ns(SessionDate,FlattenTimeEt);
 public static long Ns(DateOnly date,TimeOnly time)=>checked((TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time,DateTimeKind.Unspecified),TimeZoneInfo.FindSystemTimeZoneById(Zone)).Ticks-DateTime.UnixEpoch.Ticks)*100);
 public void Validate()
 {
  if(SessionDate==default||Contract.Length!=10||!Contract.StartsWith("ES",StringComparison.Ordinal)||!DateOnly.TryParseExact(Contract[2..],"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _))throw new InvalidDataException("Explicit ES contract/date required.");
  if(WindowStartEt<new TimeOnly(9,30)||WindowStartEt>=WindowEndEt||WindowEndEt>FlattenTimeEt||FlattenTimeEt>new TimeOnly(16,0))throw new InvalidDataException("Require 09:30 <= replay start < replay end <= flatten <= 16:00 ET.");
  if(string.IsNullOrWhiteSpace(SourceId)||string.IsNullOrWhiteSpace(OutputDirectory)||!File.Exists(RawTradesPath)||!File.Exists(PriorCompletedBarsPath))throw new InvalidDataException("Explicit existing raw and completed-bar sources required.");
  if((TemplatePayloadPath is null)!=(TemplateConfigurationPath is null)||TemplatePayloadPath is not null&&(!File.Exists(TemplatePayloadPath)||!File.Exists(TemplateConfigurationPath)))throw new InvalidDataException("Supply both existing date-specific template files, or neither for source-only preparation.");
  if(QuoteSourcePath is not null&&!File.Exists(QuoteSourcePath))throw new InvalidDataException("Explicit quote source file is absent.");
  if(ReadinessModelPath is not null&&!File.Exists(ReadinessModelPath))throw new InvalidDataException("Explicit readiness model file is absent.");
  if(PreparedCausalSourcePath is not null&&!File.Exists(PreparedCausalSourcePath))throw new InvalidDataException("Explicit prepared source cache file is absent.");
 }
 public static void ValidateSeed(long endNs,long lastTradeNs,long firstSourceNs){if(endNs>firstSourceNs||lastTradeNs>=endNs||lastTradeNs<=0)throw new InvalidDataException("Completed seed bar must precede the first original raw observation.");}
}
