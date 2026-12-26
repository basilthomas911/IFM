using Ifm.SnapshotNormalQualification;
using Ifm.ResearchNormalPreparation;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotPreparationController;
public sealed record PreparationProfileManifest(int Version,string Contract,WorkerPinnedFile ResourceTemplate,WorkerPinnedFile Effects,WorkerPinnedFile InputRecipe,WorkerPinnedFile NativeExecutable,string OriginalOwnerModuleRoot,PreparationNativeSubject NativeSubject,WorkerPinnedFile Resources);
public sealed record PreparationNativeSubject(string Dataset,string ProviderSymbol,uint Instrument,ushort Publisher);
public sealed record PreparationEffects(int Version,string Contract,bool OwnedMetadataImports,bool OwnedNats,bool NativeDefinitionProjection,bool StrategyEvaluation,bool FinancialCommit,bool NativeMarketData,bool DevelopmentResources);
public sealed record PreparationComponentProfile(PreparationProfileManifest Preparation,NormalAuditComponentProfile ResourceProfile,SnapshotRuntimeProfileBinding Binding,EsDailyCanonicalLimits Limits)
{
 public const string ProfileId="NormalPreparedHistoryComponent.v1";
 // Only finite limits are inherited; normal-audit source/effect authority is never used by this role.
 public NormalAuditComponentProfileManifest Manifest=>ResourceProfile.Manifest with{Resources=Preparation.Resources};
 public static PreparationComponentProfile Read(WorkerPinnedFile pin)
 {
  WorkerV2Files.Verify(pin);var m=WorkerV2Files.ReadJson<PreparationProfileManifest>(pin.Path,1048576);
  if(m.Version!=1||m.Contract!=ProfileId||!Path.IsPathFullyQualified(m.OriginalOwnerModuleRoot)||m.NativeSubject is not{Dataset:"GLBX.MDP3",Instrument:>0,Publisher:>0}||string.IsNullOrWhiteSpace(m.NativeSubject.ProviderSymbol)||m.NativeSubject.ProviderSymbol.Length>32)throw new InvalidDataException("PREPARATION.PROFILE.EXACT_NONFINANCIAL_ROLE_REQUIRED");
  foreach(var p in new[]{m.ResourceTemplate,m.Effects,m.InputRecipe,m.NativeExecutable,m.Resources})WorkerV2Files.Verify(p);
  var e=WorkerV2Files.ReadJson<PreparationEffects>(m.Effects.Path,65536);if(e!=new PreparationEffects(1,"PreparationEffects.v1",true,true,true,false,false,false,false))throw new InvalidDataException("PREPARATION.PROFILE.EXACT_METADATA_EFFECTS_REQUIRED");
  var source=NormalAuditComponentProfile.Read(m.ResourceTemplate);PreparationResourcePolicy.RequireExactReduction(WorkerV2Files.Read(source.Manifest.Resources.Path,1048576),WorkerV2Files.Read(m.Resources.Path,1048576));var resources=TomasAI.IFM.Application.Backtesting.CaseSupervision.SupervisionProfile.Read(WorkerV2Files.Read(m.Resources.Path,1048576),m.Resources.Sha256);if(resources.DatabaseConnections!=64||resources.TotalSeconds!=source.Binding.Resources.TotalSeconds||resources.IoSeconds!=source.Binding.Resources.IoSeconds||resources.DiskBytes!=source.Binding.Resources.DiskBytes||resources.OriginalRetentionBytes!=source.Binding.Resources.OriginalRetentionBytes)throw new InvalidDataException("PREPARATION.EXACT_ORIGINAL_PREPARATION_RESOURCE_LIMITS_REQUIRED");var manifest=source.Binding.Manifest with{ProfileId=ProfileId,Resources=m.Resources,EffectPolicySha256=m.Effects.Sha256,Recipe=new("NormalPreparedHistoryComponent.Resources.v1",true,true,false,"NonExecuting",["MetadataOnlyPreparation"]),EnforcingOwners=source.Binding.Manifest.EnforcingOwners.SetItem("NormalComposition","NormalRoot.ClosedMetadataPreparation.v1").SetItem("AuditDelivery","NoStrategyAuditEvaluation.v1")};
  return new(m,source,new(manifest,resources,new EsDailyHandoffCapability(ProfileId,false,false),pin.Sha256),source.Limits);
 }
}
public sealed record PreparationDecodedInput(WorkerPinnedFile InputPin,ResearchPreparationRecipe Recipe);
public static class PreparationInputs
{
 public static PreparationDecodedInput Read(WorkerPinnedFile pin,string root,PreparationComponentProfile profile)
 {WorkerV2Files.Within(root,pin.Path);WorkerV2Files.Verify(pin);if(pin!=profile.Preparation.InputRecipe)throw new InvalidDataException("PREPARATION.INPUT.EXACT_PROFILE_RECIPE_REQUIRED");var r=WorkerV2Files.ReadJson<ResearchPreparationRecipe>(pin.Path,1048576);ResearchPreparationInputs.Validate(r);return new(pin,r);}
}
