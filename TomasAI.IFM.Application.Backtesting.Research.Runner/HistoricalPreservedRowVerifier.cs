using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;
public sealed record ResearchPreservedRowCheck(string OfferId,string Mode,string SourceSha256,string Field,long OriginalRow,long ExpectedNs,long ActualNs,decimal? ExpectedPrice,decimal ActualPrice,bool Exact);
/// <summary>Static saved-result/source-row verification only; no strategy, simulation, broker or regenerated expected output.</summary>
public static class HistoricalPreservedRowVerifier
{
 public static ImmutableArray<ResearchPreservedRowCheck> Verify(ResearchSavedTradeSet reference,HistoricalPreservedArchive archive,IReadOnlyDictionary<string,string> originalPathsBySourceSha256)
 {
  var result=ImmutableArray.CreateBuilder<ResearchPreservedRowCheck>();
  foreach(var group in reference.Trades.GroupBy(t=>t.Opportunity.SourceSha256)){
   if(!originalPathsBySourceSha256.TryGetValue(group.Key,out var path))throw new InvalidDataException("RESEARCH.ORIGINAL_RAW12_PATH_MAPPING_ABSENT");
   if(archive.Reference(path).Sha256!=group.Key)throw new InvalidDataException("RESEARCH.RAW12_SOURCE_HASH_CONFLICT");
   using var source=archive.OpenVerified(path);if(source.Length%12!=0)throw new InvalidDataException("RESEARCH.RAW12.PARTIAL_RECORD");using var reader=new BinaryReader(source);
   foreach(var trade in group){Check("DC",trade.Opportunity.DcSourceRow,trade.DcNs,null);Check("Signal",trade.Opportunity.SignalSourceRow,trade.SignalNs,null);Check("Entry",trade.EntryRow,trade.EntryNs,trade.EntryPrice);Check("Exit",trade.ExitRow,trade.ExitNs,trade.ExitPrice);
    void Check(string field,long row,long expectedNs,decimal? expectedPrice){if(row<1||row>source.Length/12)throw new InvalidDataException("RESEARCH.ORIGINAL_RAW12_ROW_OUT_OF_RANGE");source.Position=checked((row-1)*12);var ns=reader.ReadInt64();var price=reader.ReadInt32()/4m;result.Add(new(trade.Opportunity.OfferId,trade.Opportunity.Mode,group.Key,field,row,expectedNs,ns,expectedPrice,price,ns==expectedNs&&(expectedPrice is null||price==expectedPrice)));}
   }
  }return result.ToImmutable();
 }
}
