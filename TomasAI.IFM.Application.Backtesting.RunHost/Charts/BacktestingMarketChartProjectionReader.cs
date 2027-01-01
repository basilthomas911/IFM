using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;

namespace TomasAI.IFM.Application.Backtesting.RunHost.Charts;

/// <summary>Owning committed read contexts plus the ordinary read-only Daily band history query.
/// No replay ticket, quote/provider operation, duplicate indicator calculation or account refresh occurs here.</summary>
public sealed class BacktestingMarketChartProjectionReader(IMarketDataDbReadContext store,
    Func<BacktestingChartReadContext, CancellationToken, Task<object?>>? financial = null, Action? resetFinancial = null,
    Func<CancellationToken,Task<ICollection<FuturesContractV3ReadModel>>>? vxContracts = null,
    Func<BacktestingChartReadContext,CancellationToken,Task<FuturesBbSignalReadModel[]>>? dailyBands = null,
    Func<BacktestingChartReadContext,bool>? marketOpen = null) : IBacktestingChartProjectionReader
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    readonly Dictionary<Guid, HashSet<string>> financialPoints = [];
    readonly Dictionary<(Guid Epoch,string Contract),CommittedMarketChartCursor> vxCursors=[];
    BacktestingChartProjectionBatch? pendingBatch;
    Dictionary<(Guid Epoch,string Contract),CommittedMarketChartCursor>? pendingVx;
    HashSet<string>? pendingFinancial;
    Guid pendingFinancialEpoch;
    readonly Dictionary<(Guid Run,long Generation,Guid Epoch,DateOnly Date),FuturesBbSignalReadModel[]> preparedBands=[];
    public void Reset() { financialPoints.Clear(); vxCursors.Clear(); preparedBands.Clear();pendingBatch=null;pendingVx=null;pendingFinancial=null;resetFinancial?.Invoke(); }
    public void ConfirmPublished(BacktestingChartProjectionBatch batch)
    {
        if(!ReferenceEquals(batch,pendingBatch))throw new InvalidOperationException("BACKTEST.CHARTS.PUBLICATION_ACK_FENCED");
        foreach(var pair in pendingVx!)vxCursors[pair.Key]=pair.Value;
        if(pendingFinancial is not null)
        {
            if(!financialPoints.TryGetValue(pendingFinancialEpoch,out var seen))financialPoints.Add(pendingFinancialEpoch,seen=[]);
            seen.UnionWith(pendingFinancial);
        }
        pendingBatch=null;pendingVx=null;pendingFinancial=null;
    }

    public async Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext context,
        CommittedMarketChartCursor? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        pendingBatch=null;pendingVx=null;pendingFinancial=null;
        var nextVx=new Dictionary<(Guid Epoch,string Contract),CommittedMarketChartCursor>();
        var newFinancial=new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(context.Contract) || context.LogicalUtc.Offset != TimeSpan.Zero || limit is < 1 or > 2048
            || after is not null && (after.SourceUtc.Offset != TimeSpan.Zero || after.Kind.Length > 32 || after.Identity.Length > 512))
            throw new ArgumentException("An exact bounded committed chart page is required.");
        var rows = await store.ReadCommittedMarketChartPageAsync(context.Contract, context.ValueDate,
            context.LogicalUtc, after, limit, cancellationToken).ConfigureAwait(false);
        if (rows.Count > limit) throw new InvalidDataException("BACKTEST.CHARTS.READ_BOUND");
        List<BacktestingChartPoint> points = [];
        foreach (var row in rows)
        {
            if (row.SourceUtc > context.LogicalUtc) throw new InvalidDataException("BACKTEST.CHARTS.FUTURE_SOURCE");
            using var json = JsonDocument.Parse(row.PayloadJson);
            var payload = json.RootElement;
            var timeframe = Text(payload, "timeperiod"); var configuration = Text(payload, "configurationid");
            var prefix = string.Join(" / ", new[] { timeframe, configuration }.Where(v => v.Length != 0));
            void Add(string chart, string key, string name, string color, string? label = null)
            {
                if (payload.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number
                    && value.TryGetDouble(out var number) && double.IsFinite(number))
                    points.Add(new($"{context.SessionEpoch:N}/{row.Kind}/{row.Identity}/{key}", chart,
                        prefix.Length == 0 ? name : prefix + " / " + name, color, row.SourceUtc, number, label));
            }
            switch (row.Kind)
            {
                case "price": Add("price", "closeprice", "ES close", "#61afef"); break;
                case "iti":
                    Add("iti", "intrinsicprice", "ITI", "#e5c07b", Text(payload, "intrinsictimemode") + " / " + Text(payload, "intrinsictimetrend"));
                    Add("iti", "trendextreme", "Extreme", "#98c379"); Add("iti", "trendreversal", "Reversal", "#e06c75"); break;
                case "ema":
                    Add("ema", "ema10", "EMA10", "#56b6c2"); Add("ema", "ema20", "EMA20", "#98c379");
                    Add("ema", "ema50", "EMA50", "#e5c07b"); Add("ema", "ema200", "EMA200", "#c678dd"); break;
                case "bollinger": break; // ES-BB uses the ordinary prior-Daily history query below, not current intraday frames.
                case "atr": Add("atr", "atrvalue", "ATR", "#e5c07b"); break;
                case "adx":
                    Add("adx", "adxvalue", "ADX", "#c678dd"); Add("adx", "plusdi", "+DI", "#98c379"); Add("adx", "minusdi", "−DI", "#e06c75"); break;
                case "vwap": Add("vwap", "vwap", "VWAP", "#56b6c2"); Add("vwap", "lastprice", "ES last", "#61afef"); break;
            }
        }
        var outlook = await store.GetMarketOutlookSnapshotAsync(context.Contract, context.ValueDate, cancellationToken).ConfigureAwait(false);
        var missing = new Dictionary<string, string>(StringComparer.Ordinal);
        object? bollingerHistory=null;
        if(dailyBands is null)missing["bollinger"]="Ordinary prior-day Bollinger history query is not composed.";
        else
        {
            try
            {
                var key=(context.RunId,context.Generation,context.SessionEpoch,context.ValueDate);
                if(!preparedBands.TryGetValue(key,out var history))
                {
                    var loaded=await dailyBands(context,cancellationToken).ConfigureAwait(false);
                    if(loaded.Length>40||loaded.Any(row=>row.Metadata.ValueDate>=context.ValueDate||row.Metadata.MarketDataAsOfUtc>context.LogicalUtc.UtcDateTime))
                        throw new InvalidDataException("BACKTEST.CHARTS.BOLLINGER_HISTORY_SOURCE_FENCED");
                    history=loaded.Where(row=>row.Metadata.IsValid&&row.Metadata.SignalKey.TimeFrame==TimeFrameType.Daily)
                        .GroupBy(row=>row.Metadata.ValueDate).Select(group=>group.MaxBy(row=>row.Metadata.MarketDataAsOfUtc)!).OrderBy(row=>row.Metadata.ValueDate).ToArray();
                    if(history.Length==40)preparedBands[key]=history; // Empty/incomplete history remains retryable after source preparation.
                }
                if(history.Length<40)missing["bollingerHistory"]=$"Prior Daily history is incomplete: {history.Length}/40 observations; awaiting prepared EOD data.";
                var values=history.AsEnumerable();
                if(outlook is not null&&outlook.ContractId==context.Contract&&outlook.ValueDate==context.ValueDate
                    &&outlook.MarketDataAsOfUtc<=context.LogicalUtc.UtcDateTime&&outlook.UpdatedAtUtc<=context.LogicalUtc.UtcDateTime
                    &&marketOpen?.Invoke(context)==true
                    &&outlook.FuturesBbSignal is {} current&&current.Metadata.IsValid&&current.Metadata.SignalKey.TimeFrame==TimeFrameType.Daily
                    &&current.Metadata.ValueDate==context.ValueDate&&current.Metadata.MarketDataAsOfUtc<=context.LogicalUtc.UtcDateTime
                    &&(current.LivePriceAsOfUtc is null||current.LivePriceAsOfUtc<=context.LogicalUtc))values=values.Append(current);
                bollingerHistory=BacktestingMarketOutlookWire.SerializeBollingerHistory(values.ToArray());
            }
            catch(Exception error)when(error is not OperationCanceledException)
            {missing["bollinger"]="Ordinary Bollinger history unavailable: "+error.GetType().Name;}
        }
        var vxMore=false;var vxProgress=new List<string>();var vxSourceRows=0;
        if(vxContracts is null)missing["vx"]="Authoritative VX rollover chart reader is not composed.";
        else
        {
            var candidates=(await vxContracts(cancellationToken).ConfigureAwait(false))
                .Where(row=>row.Symbol=="VX"&&row.Rollover&&row.LastTradeDate>=context.ValueDate).ToArray();
            var fronts=candidates.Where(row=>row.OnTheRun).ToArray();
            if(fronts.Length!=1)missing["vx"]="VX front-month assignment is missing or ambiguous.";
            else
            {
                var front=fronts[0];var back=candidates.Where(row=>!row.OnTheRun&&row.LastTradeDate>front.LastTradeDate)
                    .OrderBy(row=>row.LastTradeDate).ThenBy(row=>row.ContractId,StringComparer.Ordinal).FirstOrDefault();
                if(back is null)missing["vxBack"]="No active VX back-month assignment.";
                foreach(var (contract,role,color) in new[]{(front,"Front month","Fuchsia"),(back,"Back month","LightBlue")})
                {
                    if(contract is null)continue;
                    var key=(context.SessionEpoch,contract.ContractId);vxCursors.TryGetValue(key,out var cursor);
                    var vxLimit=Math.Min(limit,256);
                    var observations=await store.ReadCommittedMarketChartPageAsync(contract.ContractId,context.ValueDate,context.LogicalUtc,cursor,vxLimit,cancellationToken).ConfigureAwait(false);
                    if(observations.Count>vxLimit||observations.Any(row=>row.SourceUtc>context.LogicalUtc))throw new InvalidDataException("BACKTEST.CHARTS.VX_SOURCE_BOUND");
                    foreach(var row in observations)
                    {
                        if(row.Kind!="price")continue;
                        using var json=JsonDocument.Parse(row.PayloadJson);var payload=json.RootElement;
                        if(payload.TryGetProperty("contractid",out var id)&&id.GetString()!=contract.ContractId)
                            throw new InvalidDataException("BACKTEST.CHARTS.VX_CONTRACT_FENCED");
                        // The ordinary shell displays intraday contract prices, not each indicator horizon as a separate quote.
                        var period=Text(payload,"timeperiod");if(period.Length!=0&&period!="OneMinute")continue;
                        if(payload.TryGetProperty("closeprice",out var price)&&price.TryGetDouble(out var value)&&double.IsFinite(value)&&value>0)
                            points.Add(new($"{context.SessionEpoch:N}/vx/{contract.ContractId}/{row.Identity}","vx",$"{role} · {contract.ContractId}",color,row.SourceUtc,value));
                    }
                    if(observations.LastOrDefault() is {} lastVx)
                    {
                        var next=new CommittedMarketChartCursor(lastVx.SourceUtc,lastVx.Kind,lastVx.Identity);
                        if(cursor is not null&&Compare(next,cursor)<=0)throw new InvalidDataException("BACKTEST.CHARTS.VX_CURSOR_DID_NOT_ADVANCE");
                        nextVx[key]=next;vxProgress.Add($"{contract.ContractId}/{next.SourceUtc:O}/{next.Kind}/{next.Identity}");
                    }
                    else if(cursor is not null)vxProgress.Add($"{contract.ContractId}/{cursor.SourceUtc:O}/{cursor.Kind}/{cursor.Identity}");
                    vxMore|=observations.Count==vxLimit;vxSourceRows+=observations.Count;
                    if(observations.Count==0&&cursor is null)missing["vx"+role]="No committed intraday bars for the assigned VX contract at this logical cut.";
                }
            }
        }
        object? observed = null;
        if (outlook is not null && outlook.ValueDate == context.ValueDate
            && outlook.MarketDataAsOfUtc <= context.LogicalUtc.UtcDateTime && outlook.UpdatedAtUtc <= context.LogicalUtc.UtcDateTime)
            observed = JsonSerializer.SerializeToElement(outlook, Json);
        else missing["marketOutlook"] = "No committed Market Outlook snapshot at the captured logical time.";
        var calendar = await store.GetEconomicCalendarsAsync(context.ValueDate.ToDateTime(TimeOnly.MinValue), "US", cancellationToken).ConfigureAwait(false);
        var known = calendar.Where(value => value.CreatedOn <= context.LogicalUtc.UtcDateTime).Select(value => (object)new
        { value.EventDate, value.CountryCode, value.EventName, value.Actual, value.Forecast, value.Prior, value.Impact, value.CreatedOn }).ToArray();
        if (known.Length == 0) missing["calendar"] = "No committed calendar events known at the captured logical time.";
        object? financialSnapshot = null;
        bool financialHasMore = false; string? financialProgress = null;
        if (financial is null) missing["financial"] = "Financial observer is not composed for this run.";
        else
        {
            financialSnapshot = await financial(context, cancellationToken).ConfigureAwait(false);
            if (financialSnapshot is BacktestingFinancialChartObservation actual)
            {
                financialHasMore = !actual.JournalHistoryComplete;
                financialProgress = actual.HistoryProgressIdentity;
                if (financialHasMore) missing["financialHistoryCompleteness"] = "Bounded committed journal history has additional unread pages.";
                financialPoints.TryGetValue(context.SessionEpoch,out var seen);
                foreach (var point in actual.History.Where(point => point.SourceUtc <= context.LogicalUtc
                    && TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(point.SourceUtc) == context.ValueDate))
                    if (seen?.Contains(point.Identity)!=true&&newFinancial.Add(point.Identity)) points.Add(point);
                foreach (var gap in actual.Coverage.Where(pair => pair.Value.StartsWith("NoCoverage", StringComparison.Ordinal))) missing[gap.Key] = gap.Value;
                var current = actual.CurrentSession;
                var eligible = current is not null && current.RunId == context.RunId && current.Generation == context.Generation
                    && current.WorkerGeneration == context.WorkerGeneration && current.SessionEpoch == context.SessionEpoch
                    && current.Contract == context.Contract && current.ValueDate == context.ValueDate
                    && current.ValueDate == TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(current.LogicalUtc)
                    && context.LogicalUtc <= current.LogicalUtc && actual.AsOfUtc <= current.LogicalUtc
                    && actual.MarketHistoryThroughUtc == context.LogicalUtc;
                if (!eligible) { financialSnapshot = null; missing["currentFinancial"] = "Current financial observation is unavailable for this exact active run/session/date. Historical market and journal cutoffs remain unchanged."; }
                else financialSnapshot = actual with { History = [] };
            }
        }
        var last = rows.LastOrDefault();
        var result=new BacktestingChartProjectionBatch(last is null ? after : new(last.SourceUtc, last.Kind, last.Identity), rows.Count == limit,
            points.ToArray(), observed, known, financialSnapshot, missing, rows.Count+vxSourceRows, financialHasMore||vxMore,
            string.Join('|',new[]{financialProgress}.Concat(vxProgress).Where(value=>!string.IsNullOrEmpty(value))),bollingerHistory);
        pendingBatch=result;pendingVx=nextVx;pendingFinancial=newFinancial;pendingFinancialEpoch=context.SessionEpoch;
        return result;
    }
    static int Compare(CommittedMarketChartCursor left,CommittedMarketChartCursor right)
    {var at=left.SourceUtc.CompareTo(right.SourceUtc);if(at!=0)return at;var kind=StringComparer.Ordinal.Compare(left.Kind,right.Kind);return kind!=0?kind:StringComparer.Ordinal.Compare(left.Identity,right.Identity);}
    static string Text(JsonElement row, string field) => row.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
