using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

internal sealed record ReplayStageTimingDescriptor(string Availability,string? Path,long Bytes,string? Sha256,string? Reason);
internal sealed record ReplayStageTimingScope(Guid RunId,long Generation,string RequestSha256,string TargetRegistrySha256,
    string SourceManifestSha256,string StrategyPresetSha256);

/// <summary>End-only diagnostics. Failure to retain observation never replaces a business exception or certifies completion.</summary>
internal static class ReplayStageTimingEvidence
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1031",Justification="Optional diagnostics must preserve the original replay outcome and exception.")]
    internal static async Task<ReplayStageTimingDescriptor> WriteAsync(string directory,ReplayStageTimingScope scope,
        DateTimeOffset logicalEndUtc,ReplayStageTimingSnapshot snapshot)
    {
        try
        {
            if(scope.RunId==Guid.Empty||scope.Generation<=0||logicalEndUtc.Offset!=TimeSpan.Zero
                || new[]{scope.RequestSha256,scope.TargetRegistrySha256,scope.SourceManifestSha256,scope.StrategyPresetSha256}
                    .Any(value=>value is not {Length:64}||!value.All(char.IsAsciiHexDigitLower)))
                throw new InvalidDataException("BACKTEST.STAGE_TIMINGS.SCOPE_INVALID");
            var path=System.IO.Path.Combine(directory,"replay-stage-timings.json");
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new{Version=1,Phase="ReplayThroughCausalDrain",Scope=scope,LogicalEndUtc=logicalEndUtc,
                PhysicalDiagnosticsOnly=true,OverlappingStagesAreNotAdditiveCpu=true,
                DependenciesAreInitialPendingSnapshotAssociations=true,DependencyCaptureMaximumItems=16,
                ExcludesStartupAndWarmup=true,Timings=snapshot});
            await ReplayWorkerRun.WriteAtomicAsync(path,bytes,CancellationToken.None).ConfigureAwait(false);
            return new("Ready",path,bytes.LongLength,Convert.ToHexStringLower(SHA256.HashData(bytes)),snapshot.Complete?null:"IncompleteAggregation");
        }
        catch(Exception error){return new("Unavailable",null,0,null,error.GetType().Name);}
    }
}
