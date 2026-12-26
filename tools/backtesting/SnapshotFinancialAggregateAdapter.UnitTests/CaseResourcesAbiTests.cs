using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed class CaseResourcesAbiTests
{
 const string RequiredSha="97287ff0a5d43911ca5f95050ef6ed5a95b02e3d90ea1076c8a0c726280f8fc6";
 [Fact]public void Selected_actual_helper_owner_has_exact_required_image_and_public_identity_hook()
 {
  var actual=typeof(CaseResourceBackendOptions).Assembly;Assert.Equal(RequiredSha,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(actual.Location))));
  var root=Environment.GetEnvironmentVariable("IFM_F3_CHILD_PACKAGE_ROOT")??throw new InvalidOperationException("Explicit sealed child package required");Assert.Equal(RequiredSha,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(root,"TomasAI.IFM.Application.Backtesting.CaseResources.dll")))));
  var hook=typeof(CaseResourceBackendOptions).GetProperty("SuperviseOwnedHelperIdentity",BindingFlags.Public|BindingFlags.Instance);Assert.NotNull(hook);Assert.Equal(typeof(Action<CaseOwnedProcessIdentity>),hook.PropertyType);Assert.True(hook.GetMethod!.IsPublic);Assert.True(hook.SetMethod!.IsPublic);
 }
 [Fact]public void Exact_same_bytes_loaded_in_another_role_location_cannot_claim_child_package_ownership()
 {
  var root=Environment.GetEnvironmentVariable("IFM_F3_CHILD_PACKAGE_ROOT")??throw new InvalidOperationException("Explicit sealed child package required");var manifest=Path.Combine(root,"child-package.json");var bytes=File.ReadAllBytes(manifest);var pin=new TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerPinnedFile(manifest,bytes.LongLength,Convert.ToHexStringLower(SHA256.HashData(bytes)));using var held=new TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotConsumedPackage(pin,"ApplicationLifecycle.Runtime.v1","BootstrapReady");var error=Assert.Throws<InvalidDataException>(()=>held.RequireLoadedOwner(typeof(CaseResourceBackendOptions).Assembly));Assert.Equal("SNAPSHOT.PACKAGE.AMBIENT_OWNER_REFUSED",error.Message);
 }
 [Fact]public void Prior_same_assembly_version_owner_lacks_required_member_and_is_not_abi_equivalent()
 {
  var path=Environment.GetEnvironmentVariable("IFM_F3_LEGACY_CASE_RESOURCES")??throw new InvalidOperationException("Explicit legacy candidate module required");using var stream=File.OpenRead(path);using var pe=new PEReader(stream);var metadata=pe.GetMetadataReader();var type=metadata.TypeDefinitions.Select(h=>metadata.GetTypeDefinition(h)).Single(t=>metadata.GetString(t.Name)=="CaseResourceBackendOptions");Assert.DoesNotContain(type.GetProperties(),h=>metadata.GetString(metadata.GetPropertyDefinition(h).Name)=="SuperviseOwnedHelperIdentity");Assert.Equal(new Version(1,0,0,0),metadata.GetAssemblyDefinition().Version);
 }
}
