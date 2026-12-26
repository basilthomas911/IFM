using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace Ifm.SnapshotCaseRebindVerifier;
public sealed record CompiledOwner(string Sha256,Guid Mvid)
{
 public static CompiledOwner Read(string path){using var stream=File.OpenRead(path);if(stream.Length is <1 or >512*1024*1024)throw new InvalidDataException("Owner byte bound.");var hash=Convert.ToHexStringLower(SHA256.HashData(stream));stream.Position=0;using var pe=new PEReader(stream);var reader=pe.GetMetadataReader();return new(hash,reader.GetGuid(reader.GetModuleDefinition().Mvid));}
}
public sealed record RebindGroupHash(string GroupId,string Before,string After,int Targets);
public sealed record RebindCaseProof(string OldCaseSha256,string NewCaseSha256,string CaseId,string OldCaseCanonicalHash,string NewCaseCanonicalHash,int Snapshots,ImmutableArray<string> AllowedChangedPaths,ImmutableArray<RebindGroupHash> Groups);
public static partial class RebindVerifier
{
 public static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 public static readonly EsDailyCanonicalLimits CaseLimits=new(128,32*1024*1024,1000000);
 public const string Market="ES.Daily.ResolvedMarketCalculationPolicy.v1";
 public const string Protection=EsDailyProtectionConstructionRecipeCodec.ExtensionKey;
 static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 public static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
 public static string CaseHash(EsDailySnapshotCase value)=>EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value with{ContentHash=""},Json),true),CaseLimits);
 public static string GroupHash(IEnumerable<EsDailyStrategySnapshot> values)=>EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(values.OrderBy(s=>s.Identity.StrategyCode),Json)),CaseLimits);
}
