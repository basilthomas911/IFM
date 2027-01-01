using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests;
public sealed class NormalConfigurationTests
{
 [Fact]public void NormalModeRejectsAmbientOrMutableConfigurationAndHoldsPinnedImmutableBytes()
 {
  using var f=new WorkerKernelTests.Fixture();f.Invocation=f.Invocation with{ExecutionMode=WorkerV2ExecutionMode.NormalApplication};f.SaveInvocation();Assert.Throws<InvalidDataException>(()=>f.Kernel());
  var immutable=Path.Combine(f.Root,"package");Directory.CreateDirectory(immutable);var app=WorkerKernelTests.Fixture.Pin(Path.Combine(immutable,"appsettings.json"),"{}"u8.ToArray());var dev=WorkerKernelTests.Fixture.Pin(Path.Combine(immutable,"appsettings.Development.json"),"{}"u8.ToArray());
  var dependency=WorkerKernelTests.Fixture.Pin(Path.Combine(immutable,"selected-dependency.dll"),"fixture-only dependency"u8.ToArray());var runtimePins=new[]{f.Invocation.WorkerAssembly,app,dev,dependency};var sourcePin=WorkerKernelTests.Fixture.Pin(Path.Combine(f.Root,"source-inputs.json"),"{}"u8.ToArray());var runtimeManifest=JsonSerializer.SerializeToUtf8Bytes(new{SourceToArtifactInputs=sourcePin,Version=2,ProtocolVersion="CaseWorkerEpochFence.v2",ExecutionMode="NormalApplication",BootstrapPackageReady=true,WorkerAssembly=f.Invocation.WorkerAssembly,WorkerAssemblySha256=f.Invocation.WorkerAssembly.Sha256,Files=runtimePins.Select(pin=>new{Role="IsolatedComponentFixture",RelativePath=Path.GetRelativePath(f.Root,pin.Path).Replace('\\','/'),pin.Path,pin.Bytes,pin.Sha256})});
  var package=WorkerKernelTests.Fixture.Pin(Path.Combine(f.Root,"runtime-package.json"),runtimeManifest);f.Invocation=f.Invocation with{ConfigurationFiles=new(app,dev),RuntimePackageManifest=package};WorkerSupervisionTests.AddPins(f);f.SaveInvocation();
  using(var kernel=f.Kernel()){Assert.Throws<IOException>(()=>File.WriteAllText(dependency.Path,"tampered dependency"));Assert.Throws<IOException>(()=>File.WriteAllText(app.Path,"tampered"));Assert.Throws<InvalidOperationException>(()=>kernel.MarkReady());Assert.False(File.Exists(kernel.FileAt("startup-ready.json")));}
  File.WriteAllText(app.Path,"tampered");Assert.Throws<InvalidDataException>(()=>f.Kernel());
 }
 [Fact]public async Task NormalShapeValidatorRejectsMalformedOrDuplicateOwnedEnvelopeBeforeAnyResourceUse()
 {
  using var f=new WorkerKernelTests.Fixture();await Assert.ThrowsAsync<System.Text.Json.JsonException>(()=>ReplayWorkerInvocationGuard.ValidatePreparedPayloadAsync(f.Invocation,f.Invocation.NormalInvocation.Path));
  var duplicate="{\"Version\":1,\"Version\":1}"u8.ToArray();var pin=WorkerKernelTests.Fixture.Pin(f.Invocation.NormalInvocation.Path,duplicate);f.Invocation=f.Invocation with{NormalInvocation=pin,SourceManifest=pin,StrategyPreset=pin,TargetManifest=pin,GenerationMetadata=pin};
  await Assert.ThrowsAsync<InvalidDataException>(()=>ReplayWorkerInvocationGuard.ValidatePreparedPayloadAsync(f.Invocation,pin.Path));
 }
}
