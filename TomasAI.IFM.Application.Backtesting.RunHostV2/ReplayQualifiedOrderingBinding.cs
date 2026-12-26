using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseScheduling;
using TomasAI.IFM.Application.Backtesting.Replay;
namespace TomasAI.IFM.Application.Backtesting.RunHost;
/// <summary>Only backend-pinned data may select ordering; prepared artifacts are not automatically runtime roots.</summary>
public static class ReplayQualifiedOrderingBinding
{
 public static IReadOnlyDictionary<string,string> RuntimeMarketSourceSchemas(TomasAI.IFM.Application.Backtesting.MarketData.ReplayEsDataset dataset)
 =>dataset.MarketArchives.Concat(dataset.CompanionFutures?.SelectMany(c=>c.MarketArchives)??[]).ToDictionary(a=>a.SourceId,a=>ReplayOrderingSchemaIdentity.For("DBN.Mbp10.v3",a.Sha256),StringComparer.Ordinal);
 public static ReplayOrderingRuntime Bind(byte[] profileBytes,string trustedProfileSha256,string sourcesSha256,string timerProfileSha256,
  ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry registry,IReadOnlyDictionary<string,string> actualRuntimeSourceSchemas)
 {
  if(!ReplayOrderingProfile.IsHash(trustedProfileSha256)||Convert.ToHexStringLower(SHA256.HashData(profileBytes))!=trustedProfileSha256)throw new InvalidDataException("ORDER.UNTRUSTED_PROFILE");
  var profile=ReplayOrderingProfile.Read(profileBytes,sourcesSha256,timerProfileSha256);var roots=profile.Sources.Where(s=>s.Stage=="ReplayRoot").ToDictionary(s=>s.SourceId,StringComparer.Ordinal);
  if(roots.Count==0||roots.Count!=actualRuntimeSourceSchemas.Count||actualRuntimeSourceSchemas.Any(p=>!roots.TryGetValue(p.Key,out var source)||source.SourceSchemaSha256!=p.Value))throw new InvalidDataException("ORDER.ACTUAL_RUNTIME_SOURCE_COVERAGE");
  return ReplayOrderingRuntime.FromPinnedProfile(profileBytes,trustedProfileSha256,sourcesSha256,timerProfileSha256,clock,barrier,registry);
 }
}
