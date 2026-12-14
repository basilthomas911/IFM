using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed partial class EsDailyNativeInputQueueTests
{
    [Theory]
    [InlineData(true,false,false,true,true)]
    [InlineData(true,true,false,true,false)]
    [InlineData(true,false,true,true,false)]
    [InlineData(true,false,false,false,false)]
    [InlineData(false,false,false,true,false)]
    public void Catchup_cannot_bypass_position_protection_committed_decisions_fresh_proof_or_replay(bool live,bool exposed,bool committed,bool stale,bool allowed)
        => Assert.Equal(allowed,EsDailyNativeSessionIngress.CanCatchUpWithoutEntries(live,exposed,committed,stale));
    [Fact]
    public async Task Strict_historical_mode_keeps_original_rows_and_cannot_preserve_or_degrade_a_source()
    {
        await using var queue=new EsDailyNativeInputQueue(directory,allowLiveRecovery:false);
        await queue.AppendAsync([DatedSource(9,1)],default);await queue.AppendAsync([DatedSource(9,2)],default);
        var journal=new EsDailyInputRecoveryJournal(queue);Assert.False(journal.Enabled);
        var first=(await queue.PeekAsync(default))!;Assert.Single(first.Sources);
        Assert.Throws<InvalidOperationException>(()=>journal.Preserve(first.Sources,"No replay recovery"));
        await queue.AcknowledgeAsync(first,default);Assert.Single((await queue.PeekAsync(default))!.Sources);
        Assert.False(Directory.Exists(Path.Combine(directory,"indicator-recovery")));
        Assert.False(File.Exists(Path.Combine(directory,"bounded-dispatch-v1")));
    }

    [Fact]
    public async Task Failed_originals_are_immutable_and_survive_queue_acknowledgement_and_restart()
    {
        var originals=new[] {DatedSource(9,1),DatedSource(9,2)};
        await using(var queue=new EsDailyNativeInputQueue(directory))
        {
            await queue.AppendAsync(originals,default);var lease=(await queue.PeekAsync(default))!;
            var journal=new EsDailyInputRecoveryJournal(queue);Assert.False(journal.Contains(lease.Sources));
            journal.Preserve(lease.Sources,"ES_DAILY.CAUSAL_INDICATOR_RECEIPTS_UNAVAILABLE");
            journal.Preserve(lease.Sources,"Repeated recovery must not rewrite the original reason");
            await queue.AcknowledgeAsync(lease,default);
        }
        await using var restored=new EsDailyNativeInputQueue(directory);
        var evidence=new EsDailyInputRecoveryJournal(restored);Assert.True(evidence.Contains(originals));
        var path=Assert.Single(Directory.GetFiles(Path.Combine(directory,"indicator-recovery"),"*.json"));
        using var json=JsonDocument.Parse(File.ReadAllBytes(path));
        Assert.Equal("ES_DAILY.CAUSAL_INDICATOR_RECEIPTS_UNAVAILABLE",json.RootElement.GetProperty("Reason").GetString());
        var bytes=json.RootElement.GetProperty("OriginalSources").GetBytesFromBase64();
        var saved=MessagePackSerializer.Deserialize<byte[][]>(bytes);
        Assert.Equal(originals.Select(FuturesItiJournalEnvelope.Encode),saved,ByteArrayComparer.Instance);
        Assert.Throws<InvalidDataException>(()=>evidence.Contains([originals[0] with {FuturesPrice=7000},originals[1]]));
        Assert.Null(await restored.PeekAsync(default));
    }

    [Fact]
    public async Task Coalesced_live_lease_is_bounded_and_cannot_regroup_after_crash_and_new_arrival()
    {
        // First legacy row is retained exactly across the feature upgrade.
        await using(var queue=new EsDailyNativeInputQueue(directory))
        {
            await queue.AppendAsync([DatedSource(9,1)],default);
            await queue.AcknowledgeAsync((await queue.PeekAsync(default))!,default);
            for(var i=2;i<=70;i++)await queue.AppendAsync([DatedSource(9,i)],default);
            var lease=(await queue.PeekAsync(default))!;Assert.Equal(64,lease.Sources.Length);
            Assert.Equal(2,lease.Sources[0].SourceCursor!.Ordinal);Assert.Equal(65,lease.Sources[^1].SourceCursor!.Ordinal);
        }
        await using var reopened=new EsDailyNativeInputQueue(directory);
        await reopened.AppendAsync([DatedSource(9,71)],default);
        var restored=(await reopened.PeekAsync(default))!;
        Assert.Equal(64,restored.Sources.Length);Assert.Equal(65,restored.Sources[^1].SourceCursor!.Ordinal);
        await reopened.AcknowledgeAsync(restored,default);
        var remainder=(await reopened.PeekAsync(default))!;Assert.Equal(6,remainder.Sources.Length);
        Assert.Equal(66,remainder.Sources[0].SourceCursor!.Ordinal);Assert.Equal(71,remainder.Sources[^1].SourceCursor!.Ordinal);
    }

    [Theory]
    [InlineData("ES_DAILY.CAUSAL_INDICATOR_RECEIPTS_UNAVAILABLE",true)]
    [InlineData("ES_DAILY.ORIGINAL_CAUSAL_INDICATORS_CHANGED",true)]
    [InlineData("database timeout",false)]
    [InlineData("ES_DAILY.NATIVE_SOURCE_GAP_OR_MIXED_LINEAGE",false)]
    public void Only_known_indicator_qualification_failures_enter_automatic_recovery(string reason,bool allowed)
        => Assert.Equal(allowed,EsDailyNativeSessionIngress.IsUnqualifiedReceipt(reason));
}
