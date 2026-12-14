using System.Text.Json;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;

internal static class AllocationStackAnalysis
{
    internal static void Run(string input, string output)
    {
        var etlx = TraceLog.CreateFromEventPipeDataFile(Path.GetFullPath(input));
        using var log = new TraceLog(etlx);
        var rows = new List<object>();
        var types = new Dictionary<ulong, string>();
        foreach (var data in log.Events)
            if (data is GCBulkTypeTraceData bulk)
                for (var i = 0; i < bulk.Count; i++)
                    types[bulk.Values(i).TypeID] = bulk.Values(i).TypeName;
        var samples = 0L;
        foreach (var data in log.Events)
        {
            if (!data.EventName.Contains("Allocation", StringComparison.Ordinal)) continue;
            samples++;
            var frames = new List<string>();
            for (var frame = data.CallStack(); frame is not null && frames.Count < 64; frame = frame.Caller)
                frames.Add(frame.CodeAddress.FullMethodName);
            if (!frames.Any(frame => frame.Contains("DataBento", StringComparison.Ordinal))) continue;
            rows.Add(new { data.EventName, data.ThreadID, data.TimeStampRelativeMSec,
                Payload = data.PayloadNames.ToDictionary(name => name,
                    name => Convert.ToString(data.PayloadByName(name), System.Globalization.CultureInfo.InvariantCulture)),
                Frames = frames });
        }
        File.WriteAllText(output, JsonSerializer.Serialize(new { log.Truncated, Samples = samples, Types = types, Rows = rows }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
