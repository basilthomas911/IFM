using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

internal sealed record ReplayEsContinuationDependencies(ReplayFuturesApplicationServices Application, ReplaySeedHostServices Host,
    ITickQuoteBufferPool Pool, EmulatorLedger Ledger, BacktestingEmulatorClock EmulatorClock,
    ReplayEsReferencePersistence? References, ReplayEsSubscriptionPersistence? Subscriptions,
    ReplayEsCompositionPersistence? Composition, TimeSpan MaximumQuoteAge, ReplayQuoteProjectionSettings? QuoteProjection,ReplayQuoteProjectionAdmission ProjectionAdmission);

public sealed partial class ReplayEsMarketDataOwner
{
    readonly ReplayEsContinuationDependencies continuationDependencies;
    ReplayEsContinuousSession? continuousSession;
    Task? continuousRun;

    /// <summary>Runs one externally orchestrated range under this same API/native/
    /// clock/ledger lifetime. The caller supplies normal actor session operations;
    /// starting a second coordinator or creating capital per date is forbidden.</summary>
    public Task<T> RunContinuousAsync<T>(Guid initialSessionEpoch,IEmulatorLedgerStore emulatorStore,
        Func<ReplayEsContinuousSession,CancellationToken,Task<T>> run, CancellationToken physicalCancellation)
    {
        ArgumentNullException.ThrowIfNull(run);ArgumentNullException.ThrowIfNull(emulatorStore);
        lock(sync)
        {
            if (dataset.CompanionFutures is { Count: > 0 }) throw new ReplayNoCoverageException("UniverseMultiSessionHandoff");
            ObjectDisposedException.ThrowIf(disposing is not null,this);
            if(running is not null||continuousRun is not null)throw new InvalidOperationException("REPLAY.OWNER.ALREADY_STARTED");
            if(!businessReady()||!publisher.IsRunning||!Api.IsDatabentoFeedUp()||initializing is{IsCompletedSuccessfully:false})
                throw new InvalidOperationException("REPLAY.OWNER.BUSINESS_NOT_READY");
            if(native is not IReplayMarketSessionEpoch{SupportsSessionHandoff:true} sessionEpoch||sessionEpoch.SessionEpoch!=initialSessionEpoch)
                throw new ReplayNoCoverageException("AcknowledgedNativeSessionHandoff");
            continuousSession=new(this,sessionEpoch,emulatorStore);
            var task=Execute();continuousRun=task;return task;
        }
        async Task<T> Execute()
        {
            using var joined=CancellationTokenSource.CreateLinkedTokenSource(physicalCancellation,lifetime.Token);
            continuationDependencies.ProjectionAdmission.Admit();
            return await run(continuousSession!,joined.Token).ConfigureAwait(false);
        }
    }

    /// <summary>One stable facade with replaceable dated book/seed/view resources.
    /// It can neither advance the parent clock nor invoke Market Open/Close itself.</summary>
    public sealed class ReplayEsContinuousSession : IAsyncDisposable
    {
        readonly ReplayEsMarketDataOwner owner;
        readonly IReplayMarketSessionEpoch epoch;
        readonly ReplayEsContinuationDependencies dependencies;
        readonly IEmulatorLedgerStore emulatorStore;
        ReplayEsDataset current;
        IReplayMarketInputSource currentSource;
        ReplayMarketState currentMarket;
        IReplayApplicationPublicationSink currentPublication;
        NativeReplayFrameDispatcher dispatcher;
        IReplaySessionPreparation? preparation;
        ReplayEsCommittedSubscriptions? subscriptions;
        readonly List<LivePublication> initialization=[];
        bool released=true,closed,warmupComplete,promoted,warmingNow,disposed;
        int transitions;
        public ReplayTimeProvider Clock=>owner.clock;
        public ReplayCausalBarrier Barrier=>owner.barrier;
        public ReplayCausalWorkRegistry Registry=>owner.registry;
        public ReplayBusinessScheduler BusinessSchedule=>owner.BusinessSchedule;
        public TomasAI.IFM.Application.MarketData.Rust.Api.RustMarketDataApi Api=>owner.Api;
        public void BindDatasetAdmission(TomasAI.IFM.Application.MarketData.Databento.Resiliency.DatasetWorkerAdmissionRegistry registry,
            TomasAI.IFM.Application.MarketData.Databento.Resiliency.DatasetWorkerAdmission identity)
            => dependencies.Application.BindDatasetAdmission(registry, identity);
        public ReplayEsDataset CurrentSource=>current;
        public Guid SessionEpoch=>epoch.SessionEpoch;
        public ReplayPreparedDefinitions CurrentDefinitions{get;private set;}
        internal ReplayEsContinuousSession(ReplayEsMarketDataOwner owner,IReplayMarketSessionEpoch epoch,IEmulatorLedgerStore emulatorStore)
        {
            this.owner=owner;this.epoch=epoch;this.emulatorStore=emulatorStore;dependencies=owner.continuationDependencies;
            current=owner.dataset;currentSource=owner.source;currentMarket=owner.market;currentPublication=owner.publication;
            CurrentDefinitions=owner.PreparedDefinitions;
            dispatcher=CreateDispatcher(owner.initialHistory);
        }
        NativeReplayFrameDispatcher CreateDispatcher(ReplayInitialHistoryReceipt? initial=null)=>new(Clock,Barrier,owner.native,currentMarket,
            currentSource.SourceBindings,(_,frame,token)=>BusinessSchedule.DispatchDueAsync(frame,token),Registry,initial,currentPublication,owner.StageTimings,owner.RawArchiveReads is { } rawReads ? rawReads.ObserveApplied : null);
        void RequireFrame(ReplayCausalBarrier.Work frame)
        {
            ObjectDisposedException.ThrowIf(disposed,this);frame.RequireOwner(Barrier);Barrier.RequireFrame(Clock.Identity,frame.FrameId);
            if(Clock.ReplayFrameId!=frame.FrameId)throw new InvalidOperationException("REPLAY.SESSION.OWNER_FRAME_FENCED");
        }
        public bool HasPendingProjection=>currentPublication.HasPendingProjection;
        public ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            RequireFrame(frame);
            return currentPublication.FlushProjectionAsync(frame,token);
        }
        public ValueTask AcknowledgeNativeClockAsync(CancellationToken token)
            =>dispatcher.AcknowledgeNativeClockAsync(Clock.Identity,Clock.GetUtcNow(),token);
        public IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> ReadCurrentAsync(DateOnly valueDate,DateTimeOffset from,
            TimeSpan physicalReadBudget)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            if(valueDate!=current.ValueDate)throw new InvalidOperationException("REPLAY.SESSION.SOURCE_DATE_FENCED");
            return currentSource.ReadRange(from,current.BusinessExclusiveEndUtc,physicalReadBudget);
        }
        public async ValueTask DispatchMarketAsync(ReplayScheduledInput<ReplayMarketFrame> input,bool initializationOnly,
            ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            RequireFrame(frame);
            if(closed||initializationOnly==released)throw new InvalidOperationException("REPLAY.SESSION.SOURCE_PHASE_FENCED");
            var raw=input.Payload;
            if(initializationOnly)
            {
                var suffix=current.InitializationPublicationStartUtc??throw new ReplayNoCoverageException("DatedSessionInitializationSuffix");
                if(!warmupComplete&&ReplayInputMerge.ClockInstant(raw.AvailableNs)>=suffix)
                {owner.native.CompleteWarmup(current.Instrument);warmupComplete=true;}
                warmingNow=!warmupComplete;raw.Warmup=warmingNow?(byte)1:(byte)0;input=input with{Payload=raw};
            }
            else warmingNow=false;
            await dispatcher.DispatchInputAsync(input,frame,token).ConfigureAwait(false);
        }
        /// <summary>Called only after the normal Market Close/EOD operation has
        /// stopped the actual API feed and all its admitted effects are drained.</summary>
        public void ConfirmNormalClose(ReplayCausalBarrier.Work frame)
        {
            RequireFrame(frame);
            if(closed||!released||!dependencies.Application.IsStoppedForSession(current.ValueDate))
                throw new InvalidOperationException("REPLAY.SESSION.NORMAL_FEED_STOP_REQUIRED");
            if(HasPendingProjection)throw new InvalidOperationException("REPLAY.SESSION.PENDING_QUOTE_PROJECTION");
            var account=dependencies.Ledger.Snapshot();var checkpoint=emulatorStore.Load();
            if(dependencies.Ledger.HasPendingCommit||!account.Complete||checkpoint is null||checkpoint.Generation!=account.Generation||checkpoint.CommitRevision!=account.SourceSequence
                ||account.Positions.Any(value=>value.SignedQuantity!=0)||checkpoint.Positions.Any(value=>value.SignedQuantity!=0)
                ||checkpoint.Orders.Any(value=>!value.Filled&&!value.Cancelled)||checkpoint.PendingReplayOperations is{Length:>0})
                throw new InvalidOperationException("REPLAY.SESSION.PRIOR_EXECUTION_OR_DURABLE_CALLBACKS_NOT_CLOSED");
            dependencies.Ledger.WithdrawBacktestingQuote(dependencies.EmulatorClock,current.Contract,Clock.GetUtcNow().UtcDateTime,
                Clock.Identity.Generation,frame.FrameSequence,$"{dependencies.EmulatorClock.IsolationScope}/session-close/{current.ValueDate:yyyyMMdd}/{frame.FrameId:N}");
            released=false;closed=true;
        }
        public async Task BeginNextAsync(ReplayEsDataset next,Guid nextSessionEpoch,ReplayCausalBarrier.Work frame,CancellationToken token)
        {
            RequireFrame(frame);ArgumentNullException.ThrowIfNull(next);
            if(!closed||nextSessionEpoch==Guid.Empty||nextSessionEpoch==epoch.SessionEpoch||next.ValueDate<=current.ValueDate
                ||Clock.GetUtcNow()!=next.InitialHistoryStartUtc||(next.ReplayExecutable??next.NativeLibrary).Sha256!=owner.library.Sha256
                ||next.BusinessStartUtc<next.InitialHistoryStartUtc.AddMinutes(5)
                ||next.InitializationPublicationStartUtc is not{} suffix||suffix.Offset!=TimeSpan.Zero||suffix<next.InitialHistoryStartUtc
                ||suffix>=next.BusinessStartUtc||next.BusinessStartUtc-suffix>TimeSpan.FromSeconds(2))
                throw new ReplayNoCoverageException("ContinuousSessionExactOvernightInitialization");
            var calendar=new CmeFuturesMarketSessionCalendar();
            if(calendar.GetSession(next.ValueDate).StartUtc!=Clock.GetUtcNow()||next.BusinessStartUtc>=calendar.GetSession(next.ValueDate).EndUtc
                ||next.Version!=1||next.Contract!=next.Warmup.Contract
                ||next.Instrument!=next.Warmup.Instrument||next.Publisher!=next.Warmup.Publisher||next.ProviderSymbol!=next.Warmup.ProviderSymbol
                ||next.OriginalDefinitions.Sha256!=next.Definitions.SourceSha256||next.OriginalWarmup.Sha256!=next.Warmup.SourceSha256
                ||next.MarketArchives.Count is<1 or>4||next.AdditionalWarmup is{Count:>7})
                throw new InvalidDataException("REPLAY.SESSION.FROZEN_SOURCE_MISMATCH");
            next=next with{MarketArchives=Array.AsReadOnly(next.MarketArchives.ToArray()),AdditionalWarmup=next.AdditionalWarmup is null?null:Array.AsReadOnly(next.AdditionalWarmup.ToArray()),
                AdditionalEconomicCalendars=next.AdditionalEconomicCalendars is null?null:Array.AsReadOnly(next.AdditionalEconomicCalendars.ToArray())};
            var native=owner.native as IReplayNativeServices??throw new ReplayNoCoverageException("ContinuousNativeSourceServices");
            var engine=next.ReplayExecutable??next.NativeLibrary;
            await using var verifiedEngine=await VerifiedReplayArchive.OpenAsync(engine.Path,engine.Bytes,engine.Sha256,token).ConfigureAwait(false);
            await using var original=await VerifiedReplayArchive.OpenAsync(next.OriginalDefinitions.Path,next.OriginalDefinitions.Bytes,next.OriginalDefinitions.Sha256,token).ConfigureAwait(false);
            var definitions=await ReplayDefinitionPreparation.ReadWithProjectionAsync(native.ProjectDefinition,next.Definitions,Clock.GetUtcNow(),token).ConfigureAwait(false);
            var matches=definitions.Definitions.Where(value=>value.RawSymbol==next.ProviderSymbol).Take(2).ToArray();
            if(matches.Length!=1||matches[0].InstrumentId!=next.Instrument||matches[0].PublisherId!=next.Publisher)
                throw new ReplayNoCoverageException("ContinuousSessionAsOfDefinition");
            var model=native.ProjectFuture(matches[0],next.Contract,null,true,false);
            if(model.Symbol!="ES"||model.Currency!="USD"||model.ContractId!=next.Contract||model.MultiplierValue!=50||model.TickSize!=.25m
                ||model.LastTradeDate<=next.ValueDate||model.LastTradeDate.Month is not(3 or 6 or 9 or 12))
                throw new ReplayNoCoverageException("ContinuousSessionEsEconomicsOrExpiry");
            var warmups=new List<ReplayWarmupBarArchive>();
            await using(var warmupOrigin=await VerifiedReplayArchive.OpenAsync(next.OriginalWarmup.Path,next.OriginalWarmup.Bytes,next.OriginalWarmup.Sha256,token).ConfigureAwait(false))
                warmups.Add(await ReplayWarmupBarArchive.OpenAsync(next.Warmup,Clock,token).ConfigureAwait(false));
            foreach(var dependency in next.AdditionalWarmup??[])
            {
                if(dependency.Original.Sha256!=dependency.Prepared.SourceSha256)throw new InvalidDataException("REPLAY.SESSION.WARMUP_ORIGIN_CHANGED");
                await using var verified=await VerifiedReplayArchive.OpenAsync(dependency.Original.Path,dependency.Original.Bytes,dependency.Original.Sha256,token).ConfigureAwait(false);
                warmups.Add(await ReplayWarmupBarArchive.OpenAsync(dependency.Prepared,Clock,token).ConfigureAwait(false));
            }
            var seeds=ReplayWarmupBarArchive.Merge(warmups,Clock);
            var source=new ReplayMbp10ArchiveSource(native,"GLBX.MDP3",next.Instrument,next.Publisher,next.MarketArchives);
            var handoff=new ReplayNativeSessionHandoff(epoch.SessionEpoch,dispatcher.LastAcknowledgedSequence,Clock.GetUtcNow(),nextSessionEpoch,next.ValueDate,
                Clock.GetUtcNow(),[new(next.Instrument,next.Publisher,next.Contract,250_000_000,true)],
                source.SourceBindings.Values.Select(id=>new ReplayNativeSessionSource(id,[next.Instrument])).ToArray());
            await epoch.HandoffSessionAsync(handoff,token).ConfigureAwait(false);
            if(epoch.SessionEpoch!=nextSessionEpoch)throw new InvalidOperationException("REPLAY.SESSION.NATIVE_HANDOFF_NOT_ACKNOWLEDGED");
            var mapping=new TickContractMapping("GLBX.MDP3",next.ValueDate,next.Publisher,next.Instrument,next.Contract,AssetTypeId.Futures);
            var publication=new ReplayFuturesPublicationSink(Clock,Barrier,next.ValueDate,mapping,owner.publisher,dependencies.Pool,owner.router,()=>owner.businessReady()&&released,
                dependencies.QuoteProjection is null?null:new(()=>dependencies.ProjectionAdmission.IsActive&&owner.businessReady()&&released&&dependencies.Ledger.CanBufferBacktestingQuoteProjection(dependencies.EmulatorClock)),
                dependencies.QuoteProjection?.Capacity??1, owner.calibration, next.BusinessStartUtc,owner.StageTimings,Registry);
            var binding=new ReplayContractBinding(next.Contract,next.Instrument,next.Publisher,MarketDataLane.FuturesGlbx);
            var execution=new BacktestingEmulatorQuoteSink(dependencies.EmulatorClock,Barrier,dependencies.Ledger,binding,next.ValueDate,publication);
            var market=new ReplayMarketState(Clock,Barrier,next.ValueDate,[binding],new QuietSessionSink(this,execution));
            var nextPreparation=dependencies.References is{} references?new ReplayEsSessionPreparation(Clock,next.ValueDate,model,references.Store,references.Registrations):null;
            var nextSubscriptions=dependencies.Subscriptions is{} subscriptions?new ReplayEsCommittedSubscriptions(Clock,Barrier,subscriptions.Intent,subscriptions.Plans,dependencies.Application,model,owner.businessReady):null;
            var composition=dependencies.Composition is{} preparation?new ReplayEsCompositionPreparation(Clock,Barrier,dependencies.Application,preparation.Preparations,preparation.Plans,model,next.ValueDate,()=>owner.businessReady()&&released):null;
            var installed=false;
            try
            {
                dependencies.Application.ReplaceStoppedSession(new Dictionary<string,FuturesContractV3ReadModel>{{next.Contract,model}},new Dictionary<string,uint>{{next.Contract,next.Instrument}},market,next.ValueDate,Barrier,frame);
                dependencies.Host.ReplaceSession([seeds],nextPreparation,nextSubscriptions,composition,()=>released?null:suffix,Barrier,frame);
                owner.router.Deactivate(current.Contract);
                if(!owner.router.Activate(next.Contract))throw new InvalidOperationException("REPLAY.SESSION.ROUTE_ALREADY_OWNED");
                await AdmitPreparedCoreRouteAsync(dependencies.Application,Clock,next.ValueDate,next.Contract).ConfigureAwait(false);
                if(transitions>0){currentPublication.Dispose();currentMarket.Dispose();this.preparation?.Dispose();this.subscriptions?.Dispose();}
                current=next;currentSource=source;currentMarket=market;currentPublication=publication;
                this.preparation=nextPreparation;this.subscriptions=nextSubscriptions;CurrentDefinitions=definitions;
                closed=false;warmupComplete=false;promoted=false;warmingNow=true;initialization.Clear();transitions++;
                dispatcher=CreateDispatcher();installed=true;
            }
            finally
            {
                if(!installed){market.Dispose();publication.Dispose();nextPreparation?.Dispose();nextSubscriptions?.Dispose();}
            }
        }
        public async Task PublishInitializationAsync(ReplayCausalBarrier.Work frame,Func<bool> seedsAttached,CancellationToken token)
        {
            RequireFrame(frame);ArgumentNullException.ThrowIfNull(seedsAttached);
            if(transitions==0)
            {
                if(owner.initializing is not{IsCompletedSuccessfully:true})throw new InvalidOperationException("REPLAY.SESSION.INITIAL_STARTUP_NOT_JOINED");
                return;
            }
            if(released||closed||promoted||Clock.GetUtcNow()!=current.BusinessStartUtc||!warmupComplete
                ||!initialization.Any(value=>value.Update==3)||!seedsAttached())
                throw new InvalidOperationException("REPLAY.SESSION.GENUINE_INITIALIZATION_OR_SEED_ATTACHMENT_MISSING");
            foreach(var value in initialization)
                await currentPublication.DispatchInitializationAsync(value,Clock.Identity,frame,seedsAttached,token).ConfigureAwait(false);
            promoted=true;initialization.Clear();
        }
        public void ReleaseQualifiedSession(ReplayCausalBarrier.Work frame)
        {
            RequireFrame(frame);
            if(transitions==0){if(!Api.IsDatabentoFeedUp())throw new InvalidOperationException("REPLAY.SESSION.FIRST_FEED_NOT_READY");return;}
            if(released||closed||!promoted||Clock.GetUtcNow()!=current.BusinessStartUtc||!Api.IsDatabentoFeedUp())
                throw new InvalidOperationException("REPLAY.SESSION.QUALIFIED_FEED_AND_INITIALIZATION_REQUIRED");
            released=true;
        }
        sealed class QuietSessionSink(ReplayEsContinuousSession owner,IReplayPublicationSink next):IReplayPublicationSink
        {
            public ValueTask DispatchAsync(LivePublication value,ReplayGeneration generation,ReplayCausalBarrier.Work frame,CancellationToken token)
            {
                if(owner.released)return next.DispatchAsync(value,generation,frame,token);
                if(owner.warmingNow)throw new InvalidDataException("REPLAY.SESSION.WARMUP_PUBLISHED_BUSINESS_DATA");
                if(owner.initialization.Count>=65536)throw new InvalidDataException("REPLAY.SESSION.INITIALIZATION_SUFFIX_CAPACITY");
                owner.initialization.Add(value);return ValueTask.CompletedTask;
            }
        }
        public ValueTask DisposeAsync()
        {
            if(disposed)return ValueTask.CompletedTask;disposed=true;owner.router.Deactivate(current.Contract);
            if(transitions>0){currentPublication.Dispose();currentMarket.Dispose();preparation?.Dispose();subscriptions?.Dispose();}
            // Shared child, API, clock and ledger are disposed only by the run owner.
            return ValueTask.CompletedTask;
        }
    }
}
