using System.Security.Cryptography;
using Ifm.SnapshotNativeFeedOwner;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
public sealed class NativeFeedOwnerAbiTests
{
 [Fact]public void Exact_native_owner_exposes_actual_start_record_and_process_callback_constructor_without_executing_them()
 {
  var assembly=typeof(NativeSourceProcessStart).Assembly;Assert.Equal("27ff389bb48a5f13a81829bfd59a8118fbddbefc2415b6fdec1de3aa853f90eb",Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(assembly.Location))));
  Assert.NotNull(typeof(NativeSourceProcessStart).GetConstructor([typeof(StackProcessIdentity),typeof(string),typeof(DateTimeOffset)]));
  Assert.NotNull(typeof(BacktestingFileReplayProcess).GetConstructor([typeof(ReplayLocalFile),typeof(string),typeof(Guid),typeof(long),typeof(Guid),typeof(DateOnly),typeof(DateTimeOffset),typeof(TimeSpan),typeof(CancellationToken),typeof(Guid?),typeof(uint),typeof(Action<StackProcessIdentity>)]));
 }
}
