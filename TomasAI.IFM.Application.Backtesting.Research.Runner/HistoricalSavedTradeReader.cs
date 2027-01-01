using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;
public sealed record ResearchSavedCorpusBinding(string Dataset,string Mode,string SavedOutputSha256,string SourceManifestSha256,
 string RuleMappingVersion,string RuleMappingEvidenceSha256,ImmutableDictionary<string,EsDailyStrategyCode> RuleMapping,
 ImmutableDictionary<string,string> OriginalSourceFiles);
public sealed record ResearchSavedTrade(ResearchLegacyOpportunity Opportunity,string OriginalRule,string OriginalClock,
 long DcNs,long SignalNs,long EntryRow,long EntryNs,long ExitRow,long ExitNs,decimal EntryPrice,decimal ExitPrice,
 decimal? LogicalTarget,decimal Threshold,int Direction,string ExitReason,decimal Gross,decimal Costs,decimal Net,
 decimal MinimumNet,decimal MaximumNet,decimal LocalDrawdown,decimal? EntryFraction,string OriginalRecordJson);
public sealed record ResearchSavedTradeSet(ResearchSavedCorpusBinding Binding,ImmutableArray<ResearchSavedTrade> Trades,
 string Classification="PreservedLegacyResearchModel_NotFinancialReceipts");
/// <summary>Read-only adapter for the archived four-strategy DD2000 saved-trades shape. No research code is imported or rerun.</summary>
public static class HistoricalSavedTradeReader
{
 public static string SourceKey(string mode,DateOnly date,string contract)=>mode+"|"+date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)+"|"+contract;
 public static ResearchSavedTradeSet Read(ReadOnlyMemory<byte> originalBytes,ResearchSavedCorpusBinding binding)
 {
  bool Hash(string s)=>s is{Length:64}&&s.All(Uri.IsHexDigit);
  if(binding.Dataset is not("ExistingThree" or "PlusMorningBear" or "Bars" or "Ticks")||binding.Mode is not("Bars" or "Ticks")||(binding.Dataset is "ExistingThree" or "PlusMorningBear")&&binding.Mode!="Ticks"||binding.Dataset is "Bars"&&binding.Mode!="Bars"||binding.Dataset is "Ticks"&&binding.Mode!="Ticks"||!Hash(binding.SavedOutputSha256)||!Hash(binding.SourceManifestSha256)||string.IsNullOrWhiteSpace(binding.RuleMappingVersion)||!Hash(binding.RuleMappingEvidenceSha256)||binding.RuleMapping.Count==0||binding.OriginalSourceFiles.Values.Any(h=>!Hash(h)))
   throw new InvalidDataException("RESEARCH.PRESERVED_CORPUS_BINDING_REQUIRED");
  if(Convert.ToHexStringLower(SHA256.HashData(originalBytes.Span))!=binding.SavedOutputSha256)throw new InvalidDataException("RESEARCH.PRESERVED_OUTPUT_HASH_CONFLICT");
  using var doc=JsonDocument.Parse(originalBytes);if(!doc.RootElement.TryGetProperty(binding.Dataset,out var values)||values.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("RESEARCH.PRESERVED_DATASET_ABSENT");
  var trades=ImmutableArray.CreateBuilder<ResearchSavedTrade>();
  foreach(var row in values.EnumerateArray()){
   string Text(string key)=>row.GetProperty(key).GetString()??throw new InvalidDataException("RESEARCH.PRESERVED_TEXT_ABSENT:"+key);
   long Integer(string key)=>row.GetProperty(key).GetInt64();decimal Number(string key)=>row.GetProperty(key).GetDecimal();
   decimal? Optional(string key)=>!row.TryGetProperty(key,out var value)||value.ValueKind==JsonValueKind.Null?null:value.GetDecimal();
   var rule=Text("Rule");if(!binding.RuleMapping.TryGetValue(rule,out var target)||!Enum.IsDefined(target))throw new InvalidDataException("RESEARCH.EXPLICIT_RULE_MAPPING_ABSENT:"+rule);
   if(!DateOnly.TryParseExact(Text("Date"),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))throw new InvalidDataException("RESEARCH.PRESERVED_DATE_INVALID");
   var contract=Text("Contract");if(!binding.OriginalSourceFiles.TryGetValue(SourceKey(binding.Mode,date,contract),out var sourceHash))throw new InvalidDataException("RESEARCH.EXACT_ORIGINAL_SOURCE_MAPPING_ABSENT:"+SourceKey(binding.Mode,date,contract));
   var opportunity=new ResearchLegacyOpportunity(Text("OfferID"),sourceHash,binding.Mode,date,contract,target,Integer("DCRow"),Integer("SignalRow"));
   if(opportunity.DcSourceRow<=0||opportunity.SignalSourceRow<opportunity.DcSourceRow)throw new InvalidDataException("RESEARCH.PRESERVED_ORDINAL_INVALID");
   trades.Add(new(opportunity,rule,Text("Clock"),Integer("DCNs"),Integer("SignalNs"),Integer("EntryRow"),Integer("EntryNs"),Integer("ExitRow"),Integer("ExitNs"),Number("EntryPrice"),Number("ExitPrice"),Optional("Target"),Number("Threshold"),row.GetProperty("Direction").GetInt32(),Text("Reason"),Number("Gross"),Number("Costs"),Number("Net"),Number("Min"),Number("Max"),Number("LocalDrawdown"),Optional("Fraction"),row.GetRawText()));
  }
  return new(binding,trades.ToImmutable());
 }
}
