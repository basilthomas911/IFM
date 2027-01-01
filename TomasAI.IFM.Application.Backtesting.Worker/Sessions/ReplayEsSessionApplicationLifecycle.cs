using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.MarketData;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.MarketData;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Application.MarketData.TradeStrategySymbols;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.SystemAdmin.MarketClose;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using ContinuousSession=TomasAI.IFM.Application.Backtesting.MarketData.ReplayEsMarketDataOwner.ReplayEsContinuousSession;

namespace TomasAI.IFM.Application.Backtesting.Worker.Sessions;

/// <summary>Normal actor/application lifecycle for each dated ES session. Source
/// import, references, monthly guard renewal and EOD remain with their owning
/// services; this adapter creates neither training outcomes nor financial capital.</summary>
public sealed class ReplayEsSessionApplicationLifecycle(ReplaySessionPlanPreflightReceipt preflight,
    IActorService actors,IMarketDataFeedCommandApi feeds,IMarketSessionAnalyticsInitializer analytics,
    IApplicationOperationalReadiness readiness,IIndicatorHealthReader indicators,EsDailySessionCoordinator strategies,
    EsDailySourceReadStore history,MarketCloseCoordinator marketClose,IFuturesMarketSessionAuthority sessions,
    IMarketSessionCalendar calendar,IDbContextFactory databases,IInstrumentDefinitionStore definitions,
    ILogger<InstrumentDefinitionRefresh> definitionLogger,IDownloadLogCommandApi downloads,
    DatasetWorkerAdmissionRegistry admissions,ReplayDatasetAdmission initialAdmission,
    TradeFeedRecoveryStartupService tradeRecovery):IReplaySessionApplicationLifecycle
{
    ReplayDatasetAdmission currentAdmission=initialAdmission;
    ReplayCalendarUpdatesPreparation? updates;
    bool disposed;
    void Require(ContinuousSession market,ReplaySessionSlice session,ReplayCausalBarrier.Work frame)
    {
        ObjectDisposedException.ThrowIf(disposed,this);market.Barrier.RequireFrame(preflight.FrozenPlan.Identity,frame.FrameId);
        if(market.Clock.ReplayFrameId!=frame.FrameId||market.SessionEpoch!=session.SessionEpoch||market.CurrentSource.ValueDate!=session.Market.ValueDate)
            throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.IDENTITY_FENCED");
    }
    public async Task PrepareSessionAsync(ContinuousSession market,ReplaySessionSlice session,ReplayCausalBarrier.Work frame,CancellationToken token)
    {
        Require(market,session,frame);if(session.Sequence<=1)throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.INITIAL_STARTUP_ALREADY_OWNS_PREPARATION");
        currentAdmission=new(admissions,market.Clock,session.Market.ValueDate,session.Market.Version,market.BindDatasetAdmission);currentAdmission.Admit();
        var context=new ApplicationStartupContext(session.Market.ValueDate,market.Clock.WorkerGenerationId,frame.FrameId,frame.FrameId);
        await new ReplayInstrumentCatalogPreparation(()=>market.CurrentDefinitions,market.Clock,market.Barrier,definitions,databases.ReferenceDb,definitionLogger)
            .PrepareAsync(context,token).ConfigureAwait(false);
        await new ReplaySecuritiesReferencePreparation(market.Api,databases.SecuritiesDb,actors,market.Clock,market.Barrier,session.Market.Contract)
            .PrepareAsync(context,token).ConfigureAwait(false);
        var original=session.Market.EconomicCalendar??throw new ReplayNoCoverageException("DatedOriginalCalendar");
        var prepared=await new ReplayCalendarPreparation(original,market.Clock,market.Barrier,actors,downloads,
            session.Market.AdditionalEconomicCalendars).ImportAsync(new FmpMarketDataImportRequest(
                session.Market.ValueDate.AddDays(-1),session.Market.ValueDate.AddDays(1),false,true,["US"]),token).ConfigureAwait(false);
        if(prepared.RejectedSubmissions!=0)throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.ORIGINAL_CALENDAR_REJECTED");
        updates?.Dispose();updates=null;
        if(session.Market.AdditionalEconomicCalendars is {Count:>0} additional)
        {
            updates=new(additional,market.Clock,market.Barrier,market.BusinessSchedule,calendar,actors,downloads);
            await updates.PrepareAsync(context,token).ConfigureAwait(false);
        }
    }
    public async Task<ReplaySessionOpenReceipt> OpenAsync(ContinuousSession market,ReplaySessionSlice session,
        IReadOnlyList<ReplaySessionCloseReceipt> completedPrior,ReplayCausalBarrier.Work frame,CancellationToken token)
    {
        Require(market,session,frame);
        if(completedPrior.Count!=session.Sequence-1||completedPrior.Any(value=>value.ValueDate>=session.Market.ValueDate))
            throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.PRIOR_COMPLETED_HISTORY_REQUIRED");
        if(!market.Api.IsDatabentoFeedUp())
        {
            var start=await feeds.StartMarketDataFeedAsync(token).ConfigureAwait(false);
            if(!start.Success)throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.NORMAL_MARKET_OPEN_REJECTED:"+start.ErrorMessage);
            await UntilAsync(()=>Task.FromResult(market.Api.IsDatabentoFeedUp()),token).ConfigureAwait(false);
        }
        // This existing normal initializer waits for real date-specific consumer
        // attachments. Its completed task, not a constant/global bootstrap flag,
        // is the authorization to promote the genuine retained suffix.
        var attachmentsCompleted=false;
        await analytics.InitializeAsync(session.Market.ValueDate,token).ConfigureAwait(false);attachmentsCompleted=true;
        await market.PublishInitializationAsync(frame,()=>attachmentsCompleted,token).ConfigureAwait(false);
        await tradeRecovery.RestoreSessionAsync(session.Market.ValueDate,token).ConfigureAwait(false);
        await readiness.WaitAsync(token).ConfigureAwait(false);
        var rows=await indicators.ReadAsync(session.Market.ValueDate,token).ConfigureAwait(false);
        var required=rows.Where(value=>value.AffectsGlobalReadiness).ToArray();
        var actualBackend=await market.Api.GetBackendStatusAsync(token).ConfigureAwait(false);
        var ready=required.Length>0&&required.All(value=>value.Ready)&&actualBackend.Ready&&actualBackend.ValueDate==session.Market.ValueDate;
        if(!ready)throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.ACTUAL_DATED_INDICATORS_OR_FEED_NOT_READY");
        var account=preflight.FrozenPlan.Account;
        var activation=await strategies.ResolveAsync(account.Alias,account.FundId,account.PortfolioId,session.Market.Contract,session.Market.ValueDate,token).ConfigureAwait(false)
            ??throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.NORMAL_PARAMETER_ASSIGNMENT_OR_ACTIVATION_MISSING");
        if(activation.Id.Date!=session.Market.ValueDate||activation.Id.Contract!=session.Market.Contract||activation.ArchiveImport is not null)
            throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.FORWARD_SESSION_MUST_NOT_BE_AN_ARCHIVE_IMPORT");
        return new(market.Clock.Identity,session.SessionEpoch,session.Market.ValueDate,true,true,true);
    }
    public async Task<ReplaySessionCloseReceipt> CloseAsync(ContinuousSession market,ReplaySessionSlice session,
        ReplayCausalBarrier.Work frame,CancellationToken token)
    {
        Require(market,session,frame);var account=preflight.FrozenPlan.Account;
        // Normal close owns stop, EOD commitments, and the final operational-date
        // projection. Only inspect its durable history after those effects have
        // completed; a pre-close wait must not prevent their production.
        var close=await marketClose.CloseMarketAsync(token).ConfigureAwait(false);
        if(close.ValueDate!=session.Market.ValueDate||close.RunId==Guid.Empty)
            throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.NORMAL_CLOSE_RECEIPT_REQUIRED");
        var active=await strategies.ResolveAsync(account.Alias,account.FundId,account.PortfolioId,session.Market.Contract,session.Market.ValueDate,token).ConfigureAwait(false)
            ??throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.ACTIVE_FORWARD_SESSION_MISSING");
        if(active.ArchiveImport is not null||!active.Completed)throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.NORMAL_SOURCE_HISTORY_NOT_COMPLETED");
        var committed=await history.HistorySnapshotAsync(active.Id.HistoryId,token).ConfigureAwait(false)
            ??throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.HISTORY_PROJECTION_MISSING");
        var row=committed.Definition.Sessions.SingleOrDefault(value=>value.Date==session.Market.ValueDate&&value.Contract==session.Market.Contract)
            ??throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.COMPLETED_HISTORY_HANDOFF_MISSING");
        if(row.CompletionEventId==Guid.Empty||row.CompletionEventLogId<=0||row.CompletionStreamVersion<=0
            ||row.SourceOrdinal!=active.LastOrdinal||row.CompletedThroughNs!=active.LastEventNs)
            throw new InvalidOperationException("BACKTEST.SESSION_APPLICATION.ORIGINAL_COMPLETION_EVIDENCE_MISMATCH");
        var hash=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{committed.EventLogId,committed.StreamVersion,Session=row})));
        var next=session.Market.ValueDate.AddDays(1);while(!calendar.IsTradingDate(next))next=next.AddDays(1);
        await UntilAsync(()=>Task.FromResult(sessions.Current.OperationalValueDate==next&&!market.Api.GetRuntimeStatus().IsRunning),token).ConfigureAwait(false);
        await currentAdmission.DisposeAsync().ConfigureAwait(false);updates?.Dispose();updates=null;
        return new(market.Clock.Identity,session.SessionEpoch,session.Market.ValueDate,next,close.RunId,hash);
    }
    static async Task UntilAsync(Func<Task<bool>> read,CancellationToken token)
    {while(!await read().ConfigureAwait(false)){token.ThrowIfCancellationRequested();await Task.Delay(TimeSpan.FromMilliseconds(20),TimeProvider.System,token).ConfigureAwait(false);}}
    public async ValueTask DisposeAsync()
    {
        if(disposed)return;disposed=true;updates?.Dispose();updates=null;await currentAdmission.DisposeAsync().ConfigureAwait(false);
    }
}
