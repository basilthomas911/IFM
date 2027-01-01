using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner.UnitTests;
public sealed class HistoricalPreservedReferenceTests:IDisposable
{
 readonly string root=Path.Combine(Path.GetTempPath(),"ifm-preserved-component-"+Guid.NewGuid().ToString("N"));
 static string Hash(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
 static readonly string Evidence=new('a',64);const long Ns=1733326551816162929;
 const string Original="C:\\originals-not-read\\source.raw12";
 public HistoricalPreservedReferenceTests()=>Directory.CreateDirectory(root);
 static byte[] Raw(){using var m=new MemoryStream();using(var w=new BinaryWriter(m,Encoding.UTF8,true)){w.Write(Ns);w.Write(24000);w.Write(Ns+1);w.Write(24001);w.Write(Ns+2);w.Write(24002);}return m.ToArray();}
 static byte[] Saved()=>Encoding.UTF8.GetBytes("{\"PlusMorningBear\":[{\"Date\":\"2024-12-04\",\"Contract\":\"ES20241220\",\"Rule\":\"MorningBull\",\"Clock\":\"Bull\",\"OfferID\":\"original-offer\",\"DCRow\":1,\"DCNs\":"+Ns+",\"SignalRow\":1,\"SignalNs\":"+Ns+",\"EntryRow\":2,\"EntryNs\":"+(Ns+1)+",\"ExitRow\":3,\"ExitNs\":"+(Ns+2)+",\"EntryPrice\":6000.25,\"ExitPrice\":6000.50,\"Target\":6000.625,\"Threshold\":15,\"Direction\":1,\"Reason\":\"LegacyModelExit\",\"Gross\":12.5,\"Costs\":29.50,\"Net\":-17.00,\"Min\":-20,\"Max\":5,\"LocalDrawdown\":25,\"Fraction\":0.15}]}");
 static ResearchSavedCorpusBinding Binding(byte[] saved)=>new("PlusMorningBear","Ticks",Hash(saved),Evidence,"ExplicitControlledRuleMap.v1",Evidence,ImmutableDictionary<string,EsDailyStrategyCode>.Empty.Add("MorningBull",EsDailyStrategyCode.MorningBull),ImmutableDictionary<string,string>.Empty.Add(HistoricalSavedTradeReader.SourceKey("Ticks",new(2024,12,4),"ES20241220"),Hash(Raw())));
 HistoricalPreservedArchive Archive(){var raw=Raw();var hash=Hash(raw);var blob="blobs/"+hash[..2]+"/"+hash;Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root,blob))!);File.WriteAllBytes(Path.Combine(root,blob),raw);var manifest=JsonSerializer.SerializeToUtf8Bytes(new{Schema="IFM.LegacyResearch.VerifiedArchive.v1",ArchiveFiles=new[]{new{OriginalPath=Original,Bytes=raw.Length,Sha256=hash,ArchiveBlob=blob,CopySha256=hash,OriginalStableDuringCopy=true,DeclaredExpectedHashMatches=true}}});File.WriteAllBytes(Path.Combine(root,"archive-manifest.json"),manifest);return new(root,Hash(manifest));}
 [Fact]public void PreservedSavedReaderRetainsNanosecondsMoneyAndLogicalTargetWithoutRepricing(){var bytes=Saved();var reference=HistoricalSavedTradeReader.Read(bytes,Binding(bytes));var trade=Assert.Single(reference.Trades);Assert.Equal(Ns+1,trade.EntryNs);Assert.Equal(-17m,trade.Net);Assert.Equal(29.50m,trade.Costs);Assert.Equal(6000.625m,trade.LogicalTarget);Assert.Equal(Hash(Raw()),trade.Opportunity.SourceSha256);Assert.Contains(Ns.ToString(),trade.OriginalRecordJson);}
 [Fact]public void BindingCannotSilentlyRelabelTicksAsBarsOrReplaceMissingOriginalSource(){var bytes=Saved();Assert.Throws<InvalidDataException>(()=>HistoricalSavedTradeReader.Read(bytes,Binding(bytes) with{Mode="Bars"}));Assert.Throws<InvalidDataException>(()=>HistoricalSavedTradeReader.Read(bytes,Binding(bytes) with{OriginalSourceFiles=ImmutableDictionary<string,string>.Empty}));Assert.Throws<InvalidDataException>(()=>HistoricalSavedTradeReader.Read(bytes,Binding(bytes) with{SavedOutputSha256=Evidence}));}
 [Fact]public void ArchiveOnlyVerifierChecksOriginalExactRowsAndPriceWithoutReadingOriginalPaths(){var archive=Archive();var bytes=Saved();var reference=HistoricalSavedTradeReader.Read(bytes,Binding(bytes));var checks=HistoricalPreservedRowVerifier.Verify(reference,archive,new Dictionary<string,string>{{Hash(Raw()),Original}});Assert.Equal(4,checks.Length);Assert.All(checks,c=>Assert.True(c.Exact));var wrong=reference with{Trades=[reference.Trades[0] with{EntryNs=Ns+2}]};Assert.Contains(HistoricalPreservedRowVerifier.Verify(wrong,archive,new Dictionary<string,string>{{Hash(Raw()),Original}}),c=>!c.Exact&&c.Field=="Entry");}
 [Fact]public void ChangedArchiveBytesAreNotAcceptedAsOriginalReference(){var archive=Archive();var file=archive.Reference(Original);File.AppendAllText(Path.Combine(root,file.ArchiveBlob),"changed");Assert.Throws<InvalidDataException>(()=>archive.OpenVerified(Original));}
 public void Dispose(){var resolved=Path.GetFullPath(root);if(Path.GetDirectoryName(resolved)!=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()))||!Path.GetFileName(resolved).StartsWith("ifm-preserved-component-",StringComparison.Ordinal))throw new IOException("Unexpected component workspace path.");Directory.Delete(resolved,true);}
}

