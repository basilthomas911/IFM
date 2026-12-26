using System.Text.Json;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class FinancialEffectPolicyFileTests
{
 static (SnapshotRuntimeProfileBinding,WorkerPinnedFile) Data(){var d=new DirectoryInfo(AppContext.BaseDirectory);while(d is not null&&!Directory.Exists(Path.Combine(d.FullName,".artifacts/f3-startup/effect-pin-real-inputs")))d=d.Parent;var root=Path.Combine(d!.FullName,".artifacts/f3-startup/effect-pin-real-inputs");var options=EsDailySnapshotJson.CreateOptions();var m=JsonSerializer.Deserialize<SnapshotRuntimeProfileManifest>(File.ReadAllBytes(Path.Combine(root,"profile.json")),options)!;var path=Path.Combine(root,"effect-policy.json");var bytes=File.ReadAllBytes(path);var p=JsonSerializer.Deserialize<EsDailyEffectPolicy>(bytes,options)!;var t=m.TransportLimits!;var c=SnapshotProfileEffects.Resolve(m.Profile,p,m.EffectPolicySha256,new(t.MaximumDepth,t.MaximumSnapshotBytes,t.MaximumCollectionCount));return(new(m,null!,c,new string('a',64)),new(path,bytes.Length,WorkerV2Files.Hash(bytes)));}
 [Fact]public void Real_v4_policy_file_digest_is_distinct_from_canonical_identity(){var(b,p)=Data();Assert.NotEqual(b.Manifest.EffectPolicySha256,p.Sha256);using var lease=FinancialEffectPolicyFileLease.Open(b,p);}
 [Fact]public void Canonical_hash_cannot_be_substituted_for_actual_file_pin(){var(b,p)=Data();Assert.Throws<InvalidDataException>(()=>FinancialEffectPolicyFileLease.Open(b,p with{Sha256=b.Manifest.EffectPolicySha256}));Assert.Throws<InvalidDataException>(()=>FinancialEffectPolicyFileLease.Open(b,p with{Bytes=p.Bytes+1}));}
 [Fact]public void Actual_file_hash_cannot_be_substituted_for_canonical_profile_identity(){var(b,p)=Data();Assert.Throws<InvalidDataException>(()=>FinancialEffectPolicyFileLease.Open(b with{Manifest=b.Manifest with{EffectPolicySha256=p.Sha256}},p));}
}
