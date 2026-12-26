namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Cleanup remains observable while the original constructor exception remains primary.</summary>
public static class BacktestingPrimaryFailureLease
{
 public static void Dispose(IDisposable? lease,Exception? primary)
 {
  try{lease?.Dispose();}
  catch(Exception cleanup)when(primary is not null){primary.Data["BACKTEST.CONSTRUCTOR.READ_LEASE_CLEANUP"]=$"{cleanup.GetType().Name}: {cleanup.Message}";}
 }
}

public sealed record BacktestingNativeProcessDiagnostics(TomasAI.IFM.Application.HostLifecycle.StackOwnership.StackProcessIdentity? Identity,bool ReadinessHandshakeAccepted,bool? ObservedExited,int? ExitCode,string LastOperation,ulong OperationSequence,long StandardErrorBytes,string? StandardErrorSha256,string StandardErrorPrefixBase64,bool StandardErrorPrefixTruncated,bool StandardErrorEof,string? StandardErrorDrainFailure);
