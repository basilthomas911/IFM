using System.Diagnostics;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
public sealed class NativeConstructorStartObservationTests
{
 [Fact]public void Genuine_constructor_retains_started_managed_probe_identity_when_readiness_fails_and_joins_child()
 {
  var repo=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../"));var image=Path.Combine(repo,"tools/backtesting/SnapshotExitChildProbe/bin/Debug/net11.0/SnapshotExitChildProbe.exe");Assert.True(File.Exists(image),"Existing owned managed exit probe required");
  var directory=Path.Combine(repo,".artifacts/sp16/native-mapping-build-v7/managed-start-failure",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);StackProcessIdentity? started=null;
  // This existing managed argument-rejecting probe is deliberately NOT the Rust/native source executable.
  var error=Record.Exception(()=>new BacktestingFileReplayProcess(new(image,new FileInfo(image).Length,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(image)))),directory,Guid.NewGuid(),1,Guid.NewGuid(),new(2026,11,4),new(2026,11,4,14,30,0,TimeSpan.Zero),TimeSpan.FromSeconds(5),default,null,1,id=>started=id));
  Assert.NotNull(error);Assert.NotNull(error.Data["BACKTEST.CONSTRUCTOR.PROCESS_DIAGNOSTICS"]);using var diagnostic=System.Text.Json.JsonDocument.Parse((string)error.Data["BACKTEST.CONSTRUCTOR.PROCESS_DIAGNOSTICS"]!);Assert.True(diagnostic.RootElement.GetProperty("StandardErrorEof").GetBoolean());Assert.True(diagnostic.RootElement.GetProperty("StandardErrorBytes").GetInt64()>0);Assert.Equal(64,diagnostic.RootElement.GetProperty("StandardErrorSha256").GetString()!.Length);Assert.False(diagnostic.RootElement.GetProperty("ReadinessHandshakeAccepted").GetBoolean());Assert.NotNull(started);Assert.Equal(Path.GetFullPath(image),started.ExecutablePath);Assert.True(started.ProcessId>0);Assert.True(started.StartedUtcTicks>0);
  Assert.Throws<ArgumentException>(()=>Process.GetProcessById(started.ProcessId));Assert.False(File.Exists(Path.Combine(directory,"market-data-process.json")));
 }
 [Fact]public void Original_binary_constructor_remains_and_new_observer_is_additive(){Assert.Contains(typeof(BacktestingFileReplayProcess).GetConstructors(),c=>c.GetParameters().Length==11);Assert.Contains(typeof(BacktestingFileReplayProcess).GetConstructors(),c=>c.GetParameters().Length==12&&c.GetParameters()[^1].ParameterType==typeof(Action<StackProcessIdentity>));}
}
