using System.Globalization;
using Microsoft.AspNetCore.Http;
using TomasAI.IFM.Application.Backtesting.ResultViews;

namespace TomasAI.IFM.Application.Backtesting.Control;

public sealed record BacktestingResultsHttpQuery(string Kind, string Parent, string Period, string State,
    string? PositionId, string? Revision, string? After, int Limit)
{
    public static BacktestingResultsHttpQuery Parse(IQueryCollection query, string kind, string? positionId = null)
    {
        string[] allowed = kind == "index" ? ["parent", "revision", "after", "limit"]
            : kind == "positions" ? ["period", "state", "revision", "after", "limit"] : ["period", "revision"];
        if (query.Any(pair => !allowed.Contains(pair.Key, StringComparer.Ordinal) || pair.Value.Count != 1)
            || positionId?.Length > 256) throw new ArgumentException("BACKTEST.RESULTS.QUERY_INVALID");
        var limit = 128;
        if (query.ContainsKey("limit") && (!int.TryParse(query["limit"], NumberStyles.None, CultureInfo.InvariantCulture, out limit)
            || limit is < 1 or > 128)) throw new ArgumentException("BACKTEST.RESULTS.LIMIT_INVALID");
        var revision = query["revision"].FirstOrDefault();
        if (revision is not null && (revision.Length != 64 || !revision.All(char.IsAsciiHexDigitLower)))
            throw new ArgumentException("BACKTEST.RESULTS.REVISION_FENCED");
        return new(kind, query["parent"].FirstOrDefault() ?? "root", query["period"].FirstOrDefault() ?? "run",
            query["state"].FirstOrDefault() ?? "all", positionId, revision, query["after"].FirstOrDefault(), limit);
    }
    public object Read(BacktestingResultsData data, string? qualifier = null) => Kind switch
    {
        "index" => BacktestingResultsDataReader.Index(data, Parent, After, Limit) with { AvailabilityReason = qualifier },
        "positions" => BacktestingResultsDataReader.Positions(data, Period, State, After, Limit) with { AvailabilityReason = qualifier },
        "detail" => BacktestingResultsDataReader.Detail(data, PositionId!, Period) with { AvailabilityReason = qualifier },
        _ => throw new ArgumentException("BACKTEST.RESULTS.ROUTE_INVALID")
    };
    public string WorkerPath()
    {
        var suffix = Kind == "index" ? "" : Kind == "positions" ? "/positions" : "/positions/" + Uri.EscapeDataString(PositionId!);
        var items = new List<KeyValuePair<string, string>>();
        if (Kind == "index") items.Add(new("parent", Parent)); else items.Add(new("period", Period));
        if (Kind == "positions") items.Add(new("state", State));
        if (Kind != "detail") items.Add(new("limit", Limit.ToString(CultureInfo.InvariantCulture)));
        if (Revision is not null) items.Add(new("revision", Revision));
        if (After is not null) items.Add(new("after", After));
        return "/api/backtesting/run/results" + suffix + "?" + string.Join("&", items.Select(item => Uri.EscapeDataString(item.Key) + "=" + Uri.EscapeDataString(item.Value)));
    }
}
