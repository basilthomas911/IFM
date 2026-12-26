using System.Collections.Immutable;
using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;

namespace Ifm.SnapshotFeedPublicationBridge;

/// <summary>Accepted-publication component only. Does not own native Apply/ACK, indicator generation or runtime admission.</summary>
public sealed class NonFinancialFeedPublicationBridge
{
    const string Scope="SP16.AcceptedPublicationBridge.ComponentOnly.v1";
    readonly FeedPublicationBinding binding;readonly ReplayTimeProvider clock;readonly ReplayCausalBarrier barrier;
    readonly EsDailyFactOnlyNativeIntake native;readonly IEsDailyLiveCompletionIngress ingress;
    readonly Dictionary<long,FeedPublicationReceipt> completed=[];readonly Dictionary<long,string> sourceHashes=[];
    readonly Dictionary<long,string> marketHashes=[];
    readonly SemaphoreSlim single=new(1,1);long next;int sealedAdmission;
    Task<EsDailySnapshotIngressReceipt>? pendingIngress;
    public EsDailyFactOnlyNativeMemory NativeFacts{get;}
    public EsDailySnapshotMarketMemory MarketFacts{get;}
    public bool AdmissionSealed=>Volatile.Read(ref sealedAdmission)!=0;
    public string? SealReason{get;private set;}
    public int AcceptedLegacyDecisions=>native.AcceptedDecisions;
    public int PendingOwnerWorkCount=>Volatile.Read(ref pendingIngress) is{IsCompleted:false}?1:0;
    public async Task<bool> JoinOutstandingAsync(CancellationToken physicalToken)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(physicalToken);stop.CancelAfter(binding.PhysicalTimeoutMilliseconds);
        var acquired=false;
        try
        {
            await single.WaitAsync(stop.Token).ConfigureAwait(false);acquired=true;
            var pending=Volatile.Read(ref pendingIngress);if(pending is null)return true;
            try{await pending.WaitAsync(stop.Token).ConfigureAwait(false);return true;}
            catch when(pending.IsCompleted){return true;} // Joined failure never clears failed causal tickets or sealed admission.
        }
        catch(OperationCanceledException){return false;}
        finally{if(acquired)single.Release();}
    }
    public NonFinancialFeedPublicationBridge(FeedPublicationBinding binding,ReplayTimeProvider clock,ReplayCausalBarrier barrier,
        IMarketSessionCalendar calendar,EsDailyEffectPolicy effects,EsDailyCanonicalLimits limits,
        Func<EsDailyFactOnlyNativeMemory,EsDailySnapshotMarketMemory,ReplayTimeProvider,IEsDailyLiveCompletionIngress> composeIngress)
    {
        if(binding.Contract is not{Length:10}||!binding.Contract.StartsWith("ES",StringComparison.Ordinal)||
           !DateOnly.TryParseExact(binding.Contract[2..],"yyyyMMdd",out _)||binding.ValueDate==default||binding.OriginalSourceEpoch==Guid.Empty||
           binding.PublisherId==0||binding.InstrumentId==0||string.IsNullOrWhiteSpace(binding.MarketGeneration)||binding.MarketGeneration.Length>128||binding.FirstFrameSequence<=0||
           binding.MaximumFrames is <1 or >4096||binding.MaximumSourceCommands is <1 or >256||binding.MaximumMarketPublications is <0 or >256||
           binding.MaximumCompletions is <0 or >32||binding.MaximumFrameBytes is <1024 or >1_048_576||binding.PhysicalTimeoutMilliseconds is <1 or >30000)
            throw new ArgumentException("Finite ES-only publication binding required.",nameof(binding));
        if(clock.Identity!=barrier.Identity)throw new ArgumentException("One actual run/generation clock/barrier required.");
        var capability=SnapshotProfileEffects.Resolve(EsDailyProfile.FeedIntegration,effects,effects.ContentHash,limits);
        if(capability.AllowFinancialCommit)throw new InvalidDataException("Nonfinancial feed effect policy required.");
        this.binding=binding;this.clock=clock;this.barrier=barrier;next=binding.FirstFrameSequence;
        NativeFacts=new(Math.Min(65536,checked(binding.MaximumFrames*binding.MaximumSourceCommands)));
        MarketFacts=new(Math.Max(1,Math.Min(65536,checked(binding.MaximumFrames*Math.Max(1,binding.MaximumMarketPublications)))));
        native=new(NativeFacts,calendar,clock,8);ingress=composeIngress(NativeFacts,MarketFacts,clock)??throw new ArgumentException("Actual normal completion adapter required.");
    }
    public void SealAdmission(string reason){SealReason=reason.Length<=256?reason:reason[..256];Interlocked.Exchange(ref sealedAdmission,1);}
    public async ValueTask<FeedPublicationReceipt> DispatchAsync(ReplayCausalBarrier.Work root,AcceptedFeedPublications publication,CancellationToken physicalToken=default)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(physicalToken);stop.CancelAfter(binding.PhysicalTimeoutMilliseconds);
        using var cancelled=stop.Token.Register(()=>SealAdmission("Physical cancellation or publication deadline."));
        await single.WaitAsync(stop.Token).ConfigureAwait(false);
        ReplayCausalBarrier.Work? ticket=null;
        try
        {
            if(AdmissionSealed)throw new InvalidOperationException("FEED.PUBLICATION.ADMISSION_SEALED");
            stop.Token.ThrowIfCancellationRequested();root.RequireActive(clock.Identity);
            if(clock.ReplayFrameId!=root.FrameId||FuturesItiDeliveryProvenance.ForIntake(clock)!=FuturesItiDeliveryOrigin.CaseFeedIntake)
                throw new InvalidOperationException("FEED.PUBLICATION.ACTIVE_CASE_FRAME_REQUIRED");
            // This validates the actual root's owner, not merely equal run IDs or a copied frame GUID.
            await barrier.WaitForChildrenAsync(root,stop.Token).ConfigureAwait(false);
            var frozen=Freeze(publication);
            if(completed.TryGetValue(root.FrameSequence,out var previous))
            {
                if(previous.ContentSha256!=frozen.Hash)throw new InvalidDataException("FEED.PUBLICATION.CONFLICTING_FRAME");
                return previous with{Disposition="Duplicate",CompletionReceipts=[],OwnedPublicationStagesJoined=false};
            }
            if(root.FrameSequence!=next||completed.Count>=binding.MaximumFrames)throw new InvalidDataException("FEED.PUBLICATION.FRAME_ORDER_OR_CAPACITY");
            foreach(var source in frozen.Sources)
                if(sourceHashes.TryGetValue(source.Command.SourceCursor!.Ordinal,out var old)&&old!=source.Hash)
                {NativeFacts.Conflict(binding.OriginalSourceEpoch,source.Command.SourceCursor.Ordinal);throw new InvalidDataException("FEED.PUBLICATION.CONFLICTING_ORIGINAL_SOURCE");}
            foreach(var market in frozen.Markets)
                if(marketHashes.TryGetValue(market.Publication.PublicationSequence,out var old)&&old!=market.Hash)
                    throw new InvalidDataException("FEED.PUBLICATION.CONFLICTING_MARKET_PUBLICATION");
            ticket=root.RegisterChild(clock.Identity);
            foreach(var market in frozen.Markets)if(marketHashes.TryAdd(market.Publication.PublicationSequence,market.Hash))MarketFacts.Observe(market.Publication);
            var failures=native.SourceFailures;
            await native.ConsumeAsync(frozen.Sources.Select(s=>s.Command).ToArray(),stop.Token).ConfigureAwait(false);
            if(native.SourceFailures!=failures)throw new InvalidDataException("FEED.PUBLICATION.NATIVE_FACT_OWNER_REJECTED: "+native.LastSourceFailure);
            foreach(var source in frozen.Sources)sourceHashes.TryAdd(source.Command.SourceCursor!.Ordinal,source.Hash);
            var receipts=ImmutableArray.CreateBuilder<EsDailySnapshotIngressReceipt>();
            foreach(var completion in frozen.Completions)
            {
                stop.Token.ThrowIfCancellationRequested();var pending=ingress.ReceiveAsync(completion.Event,stop.Token).AsTask();Volatile.Write(ref pendingIngress,pending);
                receipts.Add(await pending.WaitAsync(stop.Token).ConfigureAwait(false));Volatile.Write(ref pendingIngress,null);
            }
            ticket.CompleteAfterDurableEffectsRegistered();ticket=null;
            await barrier.WaitForChildrenAsync(root,stop.Token).ConfigureAwait(false);
            var receipt=new FeedPublicationReceipt(Scope,root.FrameSequence,frozen.Hash,"PublicationStagesJoined",
                frozen.Sources.Select(s=>s.Hash).ToImmutableArray(),frozen.Markets.Select(m=>m.Hash).ToImmutableArray(),
                frozen.Completions.Select(c=>c.Hash).ToImmutableArray(),receipts.ToImmutable(),true);
            completed.Add(root.FrameSequence,receipt);next=checked(next+1);return receipt;
        }
        catch(Exception error)
        {
            SealAdmission(error.GetType().Name+": "+error.Message);
            if(ticket is not null)ticket.ReportFailure(error);throw;
        }
        finally{single.Release();}
    }
    sealed record Source(GenerateFuturesItiSignalCommand Command,string Hash);
    sealed record Market(FuturesMarketSourceObservation Publication,string Hash);
    sealed record Completion(FuturesItiSignalGeneratedCompleteEvent Event,string Hash);
    sealed record Frozen(Source[] Sources,Market[] Markets,Completion[] Completions,string Hash);
    Frozen Freeze(AcceptedFeedPublications input)
    {
        if(input.OrderedNativeInputs.IsDefault||input.MarketPublications.IsDefault||input.GenuineCompletions.IsDefault||
           input.OrderedNativeInputs.Length>binding.MaximumSourceCommands||input.MarketPublications.Length>binding.MaximumMarketPublications||input.GenuineCompletions.Length>binding.MaximumCompletions)
            throw new InvalidDataException("FEED.PUBLICATION.FRAME_ROSTER_BOUND");
        var left=binding.MaximumFrameBytes;var fingerprints=new List<string>();
        byte[] Bytes<T>(T value,bool pack)
        {
            var buffer=new LimitedBuffer(binding.MaximumFrameBytes);
            if(pack)MessagePackSerializer.Serialize(buffer,value);
            else{using var writer=new Utf8JsonWriter(buffer);JsonSerializer.Serialize(writer,value,EsDailySnapshotJson.CreateOptions());writer.Flush();}
            var bytes=buffer.Bytes();
            if(bytes.Length>left)throw new InvalidDataException("FEED.PUBLICATION.FRAME_BYTE_BOUND");left-=bytes.Length;return bytes;
        }
        var sources=input.OrderedNativeInputs.Select(s=>
        {
            var cursor=s.SourceCursor;
            if(s.StrategyDelivery!=FuturesItiDeliveryOrigin.CaseFeedIntake||s.ContractId!=binding.Contract||s.ValueDate!=binding.ValueDate||s.TimePeriod!=TimeFrameType.Daily||
               cursor is null||cursor.Epoch!=binding.OriginalSourceEpoch||cursor.Ordinal<=0||cursor.Dataset!="GLBX.MDP3"||cursor.PublisherId!=binding.PublisherId||cursor.InstrumentId!=binding.InstrumentId)throw new InvalidDataException("FEED.PUBLICATION.ORIGINAL_CASE_SOURCE_REQUIRED");
            var bytes=Bytes(s,true);var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));fingerprints.Add("source:"+hash+":"+s.StrategyDelivery);
            // Delivery is deliberately not in the immutable raw command bytes; preserve its actual separate permission.
            return new Source(MessagePackSerializer.Deserialize<GenerateFuturesItiSignalCommand>(bytes) with{StrategyDelivery=s.StrategyDelivery},hash);
        }).ToArray();
        if(sources.Select(s=>s.Command.SourceCursor!.Ordinal).Distinct().Count()!=sources.Length||
           sources.Where((s,i)=>i>0&&s.Command.SourceCursor!.Ordinal<=sources[i-1].Command.SourceCursor!.Ordinal).Any())throw new InvalidDataException("FEED.PUBLICATION.ORIGINAL_ORDER_CONFLICT");
        var markets=input.MarketPublications.Select(p=>
        {
            if(p.ContractId!=binding.Contract||p.ValueDate!=binding.ValueDate||p.Generation!=binding.MarketGeneration||p.PublicationSequence<=0||
               p.Health.Generation!=p.Generation||p.AvailableAtUtc<p.ObservedAtUtc||p.OriginalPayloadSha256 is not{Length:64}||p.OriginalPayloadSha256.Any(c=>!(c is >= '0' and <= '9' or >= 'a' and <= 'f'))||
               p.CurrentPrice is {} price&&(price.ContractId!=binding.Contract||price.PublisherId!=binding.PublisherId||price.InstrumentId!=binding.InstrumentId))throw new InvalidDataException("FEED.PUBLICATION.ACCEPTED_MARKET_SCOPE_REQUIRED");
            var bytes=Bytes(p,false);var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));fingerprints.Add("market:"+hash);
            return new Market(JsonSerializer.Deserialize<FuturesMarketSourceObservation>(bytes,EsDailySnapshotJson.CreateOptions())!,hash);
        }).ToArray();
        var completions=input.GenuineCompletions.Select(c=>
        {
            var source=sources.SingleOrDefault(s=>s.Command.CommandId==c.CommandId);
            if(c.StrategyDelivery!=FuturesItiDeliveryOrigin.CaseFeedIntake||c.Id==Guid.Empty||c.EntityId.ContractId!=binding.Contract||c.EntityId.ValueDate!=binding.ValueDate||
               c.EntityId.TimePeriod!=TimeFrameType.Daily||source is null||c.SourceCursor!=source.Command.SourceCursor)
                throw new InvalidDataException("FEED.PUBLICATION.GENUINE_COMPLETION_SOURCE_REQUIRED");
            var bytes=Bytes(c,true);var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));fingerprints.Add("completion:"+hash);
            return new Completion(MessagePackSerializer.Deserialize<FuturesItiSignalGeneratedCompleteEvent>(bytes),hash);
        }).ToArray();
        if(markets.Select(m=>m.Publication.PublicationSequence).Distinct().Count()!=markets.Length)throw new InvalidDataException("FEED.PUBLICATION.DUPLICATE_MARKET_IDENTITY");
        if(completions.Select(c=>c.Event.Id).Distinct().Count()!=completions.Length)throw new InvalidDataException("FEED.PUBLICATION.DUPLICATE_COMPLETION_ID");
        return new(sources,markets,completions,Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",fingerprints)))));
    }
    sealed class LimitedBuffer(int maximum):IBufferWriter<byte>
    {
        // Fixed bounded encoding workspace; small codec size hints may exceed the actual remaining encoded bytes.
        readonly byte[] storage=new byte[checked(maximum+65536)];int written;
        public void Advance(int count){if(count<0||count>maximum-written)throw new InvalidDataException("FEED.PUBLICATION.FRAME_BYTE_BOUND");written+=count;}
        public Memory<byte> GetMemory(int hint=0){if(hint<0||hint>storage.Length-written)throw new InvalidDataException("FEED.PUBLICATION.FRAME_BYTE_BOUND");return storage.AsMemory(written);}
        public Span<byte> GetSpan(int hint=0)=>GetMemory(hint).Span;
        internal byte[] Bytes()=>storage.AsSpan(0,written).ToArray();
    }
}
