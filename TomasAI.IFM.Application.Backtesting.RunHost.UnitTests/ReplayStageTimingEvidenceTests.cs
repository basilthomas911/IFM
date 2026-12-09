using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;
public sealed class ReplayStageTimingEvidenceTests
{
    [Fact]
    public async Task Artifact_retains_exact_scope_and_hash_and_invalid_scope_cannot_claim_ready()
    {
        var directory=Path.Combine(Path.GetTempPath(),"ifm-stage-"+Guid.NewGuid().ToString("N"));
        try
        {
            var scope=new ReplayStageTimingScope(Guid.NewGuid(),2,new('a',64),new('b',64),new('c',64),new('d',64));
            var timings=new ReplayStageTimings();timings.Enable();using(var measurement=timings.Begin(ReplayStage.RawDispatch))measurement.Succeed();
            var result=await ReplayStageTimingEvidence.WriteAsync(directory,scope,DateTimeOffset.UnixEpoch,timings.Snapshot());
            Assert.Equal("Ready",result.Availability);var bytes=await File.ReadAllBytesAsync(result.Path!);
            Assert.Equal(result.Bytes,bytes.LongLength);Assert.Equal(result.Sha256,Convert.ToHexStringLower(SHA256.HashData(bytes)));
            using var json=JsonDocument.Parse(bytes);Assert.Equal(scope.RunId,json.RootElement.GetProperty("Scope").GetProperty("RunId").GetGuid());
            Assert.Equal(scope.SourceManifestSha256,json.RootElement.GetProperty("Scope").GetProperty("SourceManifestSha256").GetString());
            Assert.True(json.RootElement.GetProperty("OverlappingStagesAreNotAdditiveCpu").GetBoolean());
            var duplicate=await ReplayStageTimingEvidence.WriteAsync(directory,scope,DateTimeOffset.UnixEpoch,timings.Snapshot());
            Assert.Equal("Unavailable",duplicate.Availability);Assert.Equal(bytes,await File.ReadAllBytesAsync(result.Path!));
            var invalid=await ReplayStageTimingEvidence.WriteAsync(directory,scope with{RunId=Guid.Empty},DateTimeOffset.UnixEpoch,timings.Snapshot());
            Assert.Equal("Unavailable",invalid.Availability);Assert.Null(invalid.Path);
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
}
