using MessagePack;
using Ifm.SnapshotFeedPublicationBridge;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;

namespace Ifm.SnapshotFeedPublicationBridge.UnitTests;
public sealed class BridgeTests
{
    [Fact]public async Task ActualFactAndMarketOwnersReachNormalFourSnapshotCaptureWithoutAcceptedSessionOrStrategyEvaluation()
    {
        var f=new BridgeFixture();var input=f.Wave();var raw=input.OrderedNativeInputs.Select(s=>MessagePackSerializer.Serialize(s)).ToArray();
        var completion=MessagePackSerializer.Serialize(input.GenuineCompletions[0]);var receipt=await f.Dispatch(input);
        Assert.True(receipt.OwnedPublicationStagesJoined);Assert.Equal("NotObserved",receipt.NativeApplyProof);Assert.Equal("NotObserved",receipt.NativeAcknowledgement);Assert.Equal("NotObserved",receipt.FinancialMutationProof);
        Assert.Equal(4,Assert.Single(receipt.CompletionReceipts).SnapshotCount);Assert.Equal(4,f.Captured.Count);
        Assert.Equal(4,f.Bridge.NativeFacts.Count);Assert.Equal(0,f.Bridge.AcceptedLegacyDecisions);Assert.Equal(0,f.Barrier.OutstandingCount);
        Assert.True(f.Bridge.NativeFacts.TryRead(f.Epoch,4,out var actualNative));Assert.Equal(4,actualNative!.Facts.BullWave!.First15Crossing!.Ordinal);
        Assert.Equal(Guid.Empty,actualNative.Facts.BullWave.Indicators.EmaEventId); // No generated EMA receipt was supplied.
        Assert.All(f.Captured,c=>{
            Assert.Equal(input.GenuineCompletions[0].CommandId,c.Snapshot.Identity.OriginalTriggerId);
            Assert.Equal(f.Epoch.ToString("D"),c.Snapshot.ObservationCut.Value!.SourceEpoch.Value);
            Assert.Equal("4",c.Snapshot.ObservationCut.Value.SourceOrdinal.Value!.ExactText);
            Assert.Equal("6001.25",c.Snapshot.Market.Value!.Bid.Value!.ExactText);
            Assert.Equal(EsDailyFieldStatus.NotAvailableAtCapture,c.Snapshot.Configuration.Status);
        });
        for(var i=0;i<raw.Length;i++)Assert.Equal(raw[i],MessagePackSerializer.Serialize(input.OrderedNativeInputs[i]));
        Assert.Equal(completion,MessagePackSerializer.Serialize(input.GenuineCompletions[0]));
    }
    [Fact]public async Task DuplicateActiveFrameDoesNotPublishOrCaptureAgain()
    {
        var f=new BridgeFixture();var input=f.Wave();var root=f.Barrier.BeginFrame(f.Identity,1);
        using var frame=f.Clock.EnterReplayFrame(f.Identity.RunId,f.Clock.WorkerGenerationId,root.FrameId);
        await f.Bridge.DispatchAsync(root,input);var count=f.Bridge.MarketFacts.RetainedPublications;
        var duplicate=await f.Bridge.DispatchAsync(root,input);Assert.Equal("Duplicate",duplicate.Disposition);Assert.Empty(duplicate.CompletionReceipts);
        Assert.Equal(4,f.Captured.Count);Assert.Equal(count,f.Bridge.MarketFacts.RetainedPublications);root.CompleteAfterDurableEffectsRegistered();
    }
    [Fact]public async Task SourceAndCompletionDuplicateInNewFrameRemainOneShotWithoutExtraMarketRetention()
    {
        var f=new BridgeFixture();var input=f.Wave();await f.Dispatch(input);var before=f.Bridge.MarketFacts.RetainedPublications;
        var receipt=await f.Dispatch(input,2);Assert.Equal("Duplicate",Assert.Single(receipt.CompletionReceipts).Disposition);
        Assert.Equal(4,f.Captured.Count);Assert.Equal(before,f.Bridge.MarketFacts.RetainedPublications);
    }
    [Theory][InlineData(FuturesItiDeliveryOrigin.Unknown)][InlineData(FuturesItiDeliveryOrigin.OperationalRecovery)][InlineData(FuturesItiDeliveryOrigin.LiveIntake)]
    public async Task RecoveryUnknownAndOrdinaryLiveProvenanceCannotBecomeCaseFeedWork(FuturesItiDeliveryOrigin origin)
    {
        var f=new BridgeFixture();var input=f.Wave();input=input with{GenuineCompletions=[input.GenuineCompletions[0] with{StrategyDelivery=origin}]};
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Dispatch(input));Assert.True(f.Bridge.AdmissionSealed);
        Assert.Equal(0,f.Bridge.NativeFacts.Count);Assert.Equal(0,f.Bridge.MarketFacts.RetainedPublications);Assert.Empty(f.Captured);
    }
    [Fact]public async Task MissingFrameClockFailsBeforePublication()
    {
        var f=new BridgeFixture();var root=f.Barrier.BeginFrame(f.Identity,1);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Bridge.DispatchAsync(root,f.Wave()).AsTask());Assert.Empty(f.Captured);Assert.Equal(0,f.Bridge.NativeFacts.Count);
    }
    [Fact]public async Task ForeignBarrierWithSameRunGenerationAndDeterministicFrameIdStillFailsActualOwnerCheck()
    {
        var f=new BridgeFixture();var foreign=new ReplayCausalBarrier(f.Identity,128);var root=foreign.BeginFrame(f.Identity,1);
        f.Barrier.BeginFrame(f.Identity,1);using var frame=f.Clock.EnterReplayFrame(f.Identity.RunId,f.Clock.WorkerGenerationId,root.FrameId);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Bridge.DispatchAsync(root,f.Wave()).AsTask());Assert.Equal(0,f.Bridge.NativeFacts.Count);
    }
    [Fact]public async Task ChangedOriginalSourceIsQuarantinedAndNoSecondCompletionCanDispatch()
    {
        var f=new BridgeFixture();var input=f.Wave();await f.Dispatch(input);
        input=input with{OrderedNativeInputs=[..input.OrderedNativeInputs.Take(3),input.OrderedNativeInputs[^1] with{FuturesPrice=6002}]};
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Dispatch(input,2));Assert.True(f.Bridge.NativeFacts.IsConflict(f.Epoch,4));Assert.Equal(4,f.Captured.Count);
    }
    [Fact]public async Task CompletionCannotClaimAnotherNativeOrdinal()
    {
        var f=new BridgeFixture();var input=f.Wave();input=input with{GenuineCompletions=[input.GenuineCompletions[0] with{SourceCursor=input.OrderedNativeInputs[0].SourceCursor}]};
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Dispatch(input));Assert.Equal(0,f.Bridge.NativeFacts.Count);Assert.Empty(f.Captured);
    }
    [Fact]public async Task FutureAcceptedQuoteDoesNotSubstituteIntoEarlierCapturedCut()
    {
        var f=new BridgeFixture();var input=f.Wave();input=input with{MarketPublications=[input.MarketPublications[0],f.Market(7000,2,f.Clock.GetUtcNow().AddSeconds(1))]};
        await f.Dispatch(input);Assert.All(f.Captured,c=>Assert.Equal("6001.25",c.Snapshot.Market.Value!.Bid.Value!.ExactText));
    }
    [Fact]public async Task GapDowngradesActualNativePrefixButDoesNotSuppressFourCaptures()
    {
        var f=new BridgeFixture();var input=f.Wave();input=input with{OrderedNativeInputs=[input.OrderedNativeInputs[0],input.OrderedNativeInputs[2],input.OrderedNativeInputs[3]]};
        var receipt=await f.Dispatch(input);Assert.Equal(4,Assert.Single(receipt.CompletionReceipts).SnapshotCount);
        Assert.True(f.Bridge.NativeFacts.TryRead(f.Epoch,4,out var last));Assert.False(last!.OriginalPrefixComplete);Assert.Equal(0,f.Bridge.AcceptedLegacyDecisions);
    }
    [Fact]public async Task TechnicalByteBoundRejectsWholeBatchBeforeAnyOwnerMutation()
    {
        var f=new BridgeFixture(b=>b with{MaximumFrameBytes=1024});await Assert.ThrowsAsync<InvalidDataException>(()=>f.Dispatch(f.Wave()));
        Assert.Equal(0,f.Bridge.NativeFacts.Count);Assert.Equal(0,f.Bridge.MarketFacts.RetainedPublications);Assert.Empty(f.Captured);
    }
    [Fact]public async Task PhysicalCancellationSealsAdmissionBeforeAnySourceWork()
    {
        var f=new BridgeFixture();var root=f.Barrier.BeginFrame(f.Identity,1);using var frame=f.Clock.EnterReplayFrame(f.Identity.RunId,f.Clock.WorkerGenerationId,root.FrameId);
        using var stop=new CancellationTokenSource();stop.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Bridge.DispatchAsync(root,f.Wave(),stop.Token).AsTask());
        Assert.True(f.Bridge.AdmissionSealed);Assert.Equal(0,f.Bridge.NativeFacts.Count);Assert.Empty(f.Captured);
    }
    [Fact]public async Task FailedDownstreamPublicationRetainsFailedCausalTicketInsteadOfClaimingJoin()
    {
        var f=new BridgeFixture(wrap:_=>new FailedIngress());await Assert.ThrowsAsync<IOException>(()=>f.Dispatch(f.Wave()));
        Assert.True(f.Bridge.AdmissionSealed);Assert.True(f.Barrier.OutstandingCount>1);
        await Assert.ThrowsAsync<IOException>(()=>f.Barrier.WaitForQuiescenceAsync(default));
    }
    [Fact]public async Task UncooperativeAsyncOwnerTimesOutSealsAndRemainsTrackedUntilActualJoin()
    {
        var owner=new StalledIngress();var f=new BridgeFixture(b=>b with{PhysicalTimeoutMilliseconds=50},_=>owner);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Dispatch(f.Wave()));Assert.True(f.Bridge.AdmissionSealed);
        Assert.Equal(1,f.Bridge.PendingOwnerWorkCount);Assert.True(f.Barrier.OutstandingCount>1);
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();Assert.False(await f.Bridge.JoinOutstandingAsync(cancelled.Token));
        owner.Completion.SetResult(new("ControlledLateOwnerReply",0,0));Assert.True(await f.Bridge.JoinOutstandingAsync(default));
        Assert.Equal(0,f.Bridge.PendingOwnerWorkCount);Assert.True(f.Bridge.AdmissionSealed);Assert.Empty(f.Captured);
    }
    [Fact]public async Task ContradictoryMarketIdentityRejectsBeforeAnyOwnerMutation()
    {
        var f=new BridgeFixture();var input=f.Wave();input=input with{MarketPublications=[input.MarketPublications[0],f.Market(7000)]};
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Dispatch(input));Assert.Equal(0,f.Bridge.MarketFacts.RetainedPublications);Assert.Equal(0,f.Bridge.NativeFacts.Count);
    }
    [Fact]public async Task DeclaredFrameCapacityDoesNotEvictOneShotIdentityAndReopenOldWork()
    {
        var f=new BridgeFixture(b=>b with{MaximumFrames=1});var input=f.Wave();await f.Dispatch(input);
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Dispatch(input,2));Assert.Equal(4,f.Captured.Count);Assert.True(f.Bridge.AdmissionSealed);
    }
    [Fact]public void FinancialLifecycleEffectPolicyCannotConstructThisPublicationBridge()
    {
        var f=new BridgeFixture();var constructed=false;
        Assert.Throws<InvalidDataException>(()=>new NonFinancialFeedPublicationBridge(f.Binding,f.Clock,f.Barrier,
            new TomasAI.IFM.Application.MarketData.Databento.Historical.CmeFuturesMarketSessionCalendar(),
            TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotProfileEffects.Create(EsDailyProfile.ApplicationLifecycle,BridgeFixture.Limits),BridgeFixture.Limits,
            (_,_,_)=>{constructed=true;return new FailedIngress();}));Assert.False(constructed);
    }
    [Fact]public async Task WrongInstrumentOrEpochCannotReachNormalSourceOwner()
    {
        var f=new BridgeFixture();var input=f.Wave();input=input with{OrderedNativeInputs=[input.OrderedNativeInputs[0] with{SourceCursor=input.OrderedNativeInputs[0].SourceCursor! with{InstrumentId=999}}]};
        await Assert.ThrowsAsync<InvalidDataException>(()=>f.Dispatch(input));Assert.Equal(0,f.Bridge.NativeFacts.Count);Assert.Empty(f.Captured);
    }
    sealed class StalledIngress:IEsDailyLiveCompletionIngress
    {
        internal readonly TaskCompletionSource<EsDailySnapshotIngressReceipt> Completion=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ValueTask<EsDailySnapshotIngressReceipt> ReceiveAsync(TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events.FuturesItiSignalGeneratedCompleteEvent c,CancellationToken t=default)=>new(Completion.Task);
    }
    sealed class FailedIngress:IEsDailyLiveCompletionIngress
    {public ValueTask<EsDailySnapshotIngressReceipt> ReceiveAsync(TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events.FuturesItiSignalGeneratedCompleteEvent c,CancellationToken t=default)=>throw new IOException("Controlled owning publication failure");}
}
