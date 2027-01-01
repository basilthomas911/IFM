using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Independent committed read projections. This is an observer, not a
/// business frame, actor request, replay acknowledgement or reconciliation grant.</summary>
public sealed record BacktestingReadonlyPublication(Guid RunId, long Generation, Guid WorkerGeneration,
    DateTimeOffset LogicalUtc, string Consistency, object Snapshot, object Dashboard, object Sidebar,
    object? Financial, IReadOnlyDictionary<string,string> NoCoverage,BacktestingStrategyPage? StrategyPage);

/// <summary>Read-only observation dependencies, separated from ownership of actors, capital and the replay driver.</summary>
public sealed record BacktestingReadonlySession(IServiceProvider Services,
    TomasAI.IFM.Application.Backtesting.Replay.ReplayTimeProvider Clock,
    Func<TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels.MarketDataFeedRuntimeStatusReadModel> ReadFeed);

public static class BacktestingReadonlyPublications
{
    public const string Route = "/api/backtesting/run/publications";
    public const string RunHeader = "X-IFM-Backtesting-Run";
    public const string GenerationHeader = "X-IFM-Backtesting-Generation";

    /// <summary>Maps only GET. A per-run private capability and exact run fence
    /// are both mandatory. Financial output is a retained completed report; this
    /// endpoint must never initiate reconciliation while a frame is settling.</summary>
    public static IEndpointConventionBuilder MapBacktestingReadonlyPublications(this IEndpointRouteBuilder routes,
        Func<ReplayApplicationSession?> current, Guid runId, long generation, string contract,
        BacktestingControlHttpAccess access, Func<object?>? completedFinancial = null,BacktestingReadonlyScope? scope=null)
        =>routes.MapBacktestingReadonlySource(()=>current() is {} session
            ?new(session.Services,session.Clock,()=>session.Market.Api.GetRuntimeStatus()):null,
            runId,generation,contract,access,completedFinancial,scope);

    public static IEndpointConventionBuilder MapBacktestingReadonlySource(this IEndpointRouteBuilder routes,
        Func<BacktestingReadonlySession?> current,Guid runId,long generation,string contract,
        BacktestingControlHttpAccess access,Func<object?>? completedFinancial=null,BacktestingReadonlyScope? scope=null)
    {
        if (runId == Guid.Empty || generation <= 0 || contract is not { Length: 10 } || !contract.StartsWith("ES",StringComparison.Ordinal))
            throw new ArgumentException("An exact ES replay observer identity is required.");
        long sequence=0;
        var mapped=routes.MapGet(Route, async (HttpContext http) =>
        {
            if (!access.Allows(http)) return Results.Unauthorized();
            if (!Matches(http,runId,generation)) return Results.Conflict(new { Code="BACKTEST.OBSERVER.GENERATION_FENCED" });
            var session=current();
            if (session is null) return Results.Json(new { Code="BACKTEST.OBSERVER.STARTUP_PENDING" },statusCode:503);
            if (session.Clock.Identity.RunId!=runId || session.Clock.Identity.Generation!=generation)
                return Results.Conflict(new { Code="BACKTEST.OBSERVER.SESSION_FENCED" });
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            var now=session.Clock.GetUtcNow();
            var feed=session.ReadFeed();
            if (feed.ActiveValueDate is not { } date) return Results.Json(new { Code="BACKTEST.OBSERVER.FEED_NOT_READY" },statusCode:503);
            var databases=session.Services.GetRequiredService<IDbContextFactory>();
            // Direct owning read context: no actor message, mutable consumer
            // cache restore, account refresh or source admission is performed.
            var iti=await databases.MarketDataDb.GetFuturesItiTimeFrameStateAsync(contract,TimeFrameType.Daily,date,deadline.Token).ConfigureAwait(false);
            BacktestingStrategyPage? page=null;
            if(scope is not null)
            {
                BacktestingStrategyCursor? cursor=null;
                try {cursor=ReadCursor(http);}
                catch(ArgumentException error){return Results.BadRequest(new {Code="BACKTEST.OBSERVER.CURSOR_INVALID",Reason=error.Message});}
                var calendar=session.Services.GetRequiredService<IMarketSessionCalendar>();var bounds=calendar.GetSession(date);
                var end=now<bounds.EndUtc?now:bounds.EndUtc;
                page=await BacktestingReadonlyStrategyProjection.ReadAsync(databases.TradeDb,scope,contract,date,bounds.StartUtc.UtcDateTime,end.UtcDateTime,32,cursor,deadline.Token).ConfigureAwait(false);
            }
            var startup=session.Services.GetRequiredService<IApplicationStartupStatusStore>().Current;
            var signals=(page?.Signals??[]).Concat(iti is null?[]:[iti]).DistinctBy(BacktestingReadonlyStrategyProjection.SignalIdentity).OrderBy(value=>value.IntrinsicTime)
                .Select(value=>new{identity=BacktestingReadonlyStrategyProjection.SignalIdentity(value),utcSeconds=new DateTimeOffset(DateTime.SpecifyKind(value.IntrinsicTime,DateTimeKind.Utc)).ToUnixTimeMilliseconds()/1000d,
                    marketSeconds=(double?)null,price=value.IntrinsicPrice,direction=value.IntrinsicTimeTrend.ToString(),tooltip=$"{value.IntrinsicTimeMode}; original persisted ITI trigger."}).ToArray();
            now=session.Clock.GetUtcNow(); // End-of-read business time, never a workstation clock.
            var snapshot=new { schema=1,epoch=session.Clock.WorkerGenerationId.ToString("D"),generation=Interlocked.Increment(ref sequence),mode="Backtesting",
                workflowId="",revision=iti?.SequenceId??0,roots=Array.Empty<object>(),rows=page?.Rows??[],signals,
                pageNumber=1,pageCount=0,totalRows=0,hasMore=page?.HasMore??false,
                status=page is null?"Workflow queue scope is not published for this run.":"Read-only committed ES/Daily Strategy Updates.",header="ES / Daily Backtesting",contractId=contract,timeFrame="Daily" };
            var hasOutlook = session.Services.GetRequiredService<SimpleInjector.Container>()
                .GetInstance<TomasAI.IFM.Application.MarketData.MarketOutlook.IMarketOutlookHotCache>()
                .TryGetCurrent(new(contract,date), out var outlook);
            hasOutlook = hasOutlook && outlook.ValueDate == date && outlook.MarketDataAsOfUtc <= now.UtcDateTime && outlook.UpdatedAtUtc <= now.UtcDateTime;
            var dashboard=new { title="Backtesting",feedRunning=(bool?)feed.IsRunning,feedHealth=feed.IsRunning?"Unknown":"Inactive",
                feedHealthReason="Recorded-file feed observation; full feed and indicator evidence is reported in Backtesting Output.",
                status=$"{contract} | {date:yyyy-MM-dd}",outlookSnapshot=hasOutlook ? BacktestingMarketOutlookWire.Serialize(outlook) : (System.Text.Json.JsonElement?)null,
                outlookStatus=hasOutlook ? "" : "Market Outlook is warming from replay inputs." };
            var consoleOwner = session.Services.GetRequiredService<TomasAI.IFM.Application.Backtesting.CaseData.HarnessRunScope>();
            var consoleHistory = session.Services.GetRequiredService<TomasAI.IFM.Application.Backtesting.CaseData.HarnessPublicationHistory<TomasAI.IFM.Shared.StatusConsole.Events.StatusConsoleLoggedEvent>>();
            TomasAI.IFM.Application.Backtesting.CaseData.HarnessPublicationPage<TomasAI.IFM.Shared.StatusConsole.Events.StatusConsoleLoggedEvent> consolePage;
            try { consolePage = consoleHistory.Read(consoleOwner, ReadConsoleCursor(http.Request.Query), 1024); }
            catch (ArgumentException error) { return Results.BadRequest(new {Code="BACKTEST.OBSERVER.CONSOLE_CURSOR_INVALID",Reason=error.Message}); }
            catch (InvalidDataException) { return Results.Conflict(new {Code="BACKTEST.OBSERVER.CONSOLE_CURSOR_FENCED"}); }
            var sidebar=new { feedControl=new { ready=false,canToggle=false,busy=false,active=feed.IsRunning },period="",country="",countries=Array.Empty<string>(),
                date=date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),calendarRows=Array.Empty<object>(),statusRows=consolePage.Items.Select(item => new { id=$"{runId:N}/{generation}/{item.Id:D}",
                    time=item.Value.StatusConsoleLog.StatusDate.ToString("O",CultureInfo.InvariantCulture),message=item.Value.StatusConsoleLog.Message }).ToArray(),
                consoleCursor=new {consolePage.EarliestSequence,consolePage.ThroughSequence,consolePage.NextSequence,consolePage.RetentionGap,consolePage.HasMore},
                busy=false,error=consolePage.RetentionGap?"Earlier status messages exceeded the display-history limit.":"",errorSequence=consolePage.RetentionGap?consolePage.ThroughSequence:0 };
            IReadOnlyDictionary<string,string> missing=new Dictionary<string,string>(StringComparer.Ordinal)
            {
                ["signalHistory"]="Only committed workflow trigger signals and the latest ITI state are included; a complete signal-history page is not synthesized.",
                ["calendar"]="Calendar display projection is not published by this endpoint.",
                ["tradeAndFundScreens"]="Interactive Trade/Fund projection adapters are not published by this endpoint."
            };
            if(!hasOutlook)((Dictionary<string,string>)missing)["marketOutlook"]="Market Outlook is warming from replay inputs.";
            if(page is null)((Dictionary<string,string>)missing)["workflowHistory"]="An exact Portfolio/Fund queue scope was not supplied by the run owner.";
            return Results.Json(new BacktestingReadonlyPublication(runId,generation,session.Clock.WorkerGenerationId,now,
                "Independent committed projections; no cross-store atomic snapshot or in-flight reconciliation is asserted.",snapshot,dashboard,sidebar,completedFinancial?.Invoke(),missing,page));
        });
        routes.MapGet("/api/backtesting/run/workflows/{workflowId}",async(string workflowId,HttpContext http)=>
        {
            if(!access.Allows(http))return Results.Unauthorized();
            if(!Matches(http,runId,generation))return Results.Conflict(new{Code="BACKTEST.OBSERVER.GENERATION_FENCED"});
            if(!Guid.TryParseExact(workflowId,"D",out var id)||id==Guid.Empty)return Results.BadRequest(new{Code="BACKTEST.OBSERVER.NATIVE_WORKFLOW_UUID_REQUIRED"});
            var session=current();if(session is null)return Results.Json(new{Code="BACKTEST.OBSERVER.STARTUP_PENDING"},statusCode:503);
            if(scope is null||session.Clock.Identity.RunId!=runId||session.Clock.Identity.Generation!=generation)return Results.Conflict(new{Code="BACKTEST.OBSERVER.SESSION_FENCED"});
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);deadline.CancelAfter(TimeSpan.FromSeconds(5));
            var date=session.ReadFeed().ActiveValueDate;
            var view=await session.Services.GetRequiredService<IDbContextFactory>().TradeDb.GetIntrinsicTimeStrategyWorkflowViewAsync(new StrategyWorkflowId(id),deadline.Token).ConfigureAwait(false);
            if(view is null||view.WorkflowId.Value!=id||view.EntityId.ItiSignalEntityId is not{TimePeriod:TimeFrameType.Daily} signal
                ||signal.ContractId!=contract||signal.ValueDate!=date||view.EntityId.Assignment is not{} assigned
                ||assigned.PortfolioId!=scope.PortfolioId||assigned.FundId!=scope.FundId||assigned.Family!=scope.Family)return Results.NotFound(new{Code="BACKTEST.OBSERVER.WORKFLOW_SCOPE_UNAVAILABLE"});
            return Results.Json(new{RunId=runId,Generation=generation,WorkflowId=id,Revision=view.WorkflowRevision,
                Roots=BacktestingReadonlyStrategyProjection.Details(view),Status=view.Status.ToString(),Outcome=view.Outcome.ToString()});
        });
        return mapped;
    }

    public static bool Matches(HttpContext context,Guid runId,long generation)
    {
        var run=context.Request.Headers[RunHeader]; var version=context.Request.Headers[GenerationHeader];
        return run.Count==1 && version.Count==1 && Guid.TryParse(run[0],out var id) && id==runId
            && long.TryParse(version[0],NumberStyles.None,CultureInfo.InvariantCulture,out var parsed) && parsed==generation;
    }

    public static BacktestingStrategyCursor? ReadCursor(HttpContext context)
    {
        var query=context.Request.Query;
        var keys=new[]{"beforeAt","beforeSequence","beforeWorkflowId"};
        if(keys.All(key=>!query.ContainsKey(key)))return null;
        if(keys.Any(key=>query[key].Count!=1)||!DateTime.TryParse(query["beforeAt"][0],CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var at)||at.Kind!=DateTimeKind.Utc
            ||!long.TryParse(query["beforeSequence"][0],NumberStyles.None,CultureInfo.InvariantCulture,out var sequence)||sequence<0
            ||!Guid.TryParseExact(query["beforeWorkflowId"][0],"D",out var id)||id==Guid.Empty)
            throw new ArgumentException("All cursor fields, a UTC timestamp, nonnegative sequence and canonical UUID are required.");
        return new(at,sequence,id);
    }

    public static long ReadConsoleCursor(IQueryCollection query)
    {
        if (!query.TryGetValue("consoleAfter",out var value)) return 0;
        if (value.Count!=1 || !long.TryParse(value[0],NumberStyles.None,CultureInfo.InvariantCulture,out var sequence) || sequence<0)
            throw new ArgumentException("One nonnegative console sequence is required.");
        return sequence;
    }
}
