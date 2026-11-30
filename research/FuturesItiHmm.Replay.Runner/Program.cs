using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Research.FuturesItiHmm.Replay;

var json = new JsonSerializerOptions { WriteIndented = true, RespectRequiredConstructorParameters = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
if (args.Length == 3 && args[0] == "--dynamic") return DynamicPilot.Run(args[1],args[2]);
if (args.Length == 5 && args[0] == "--fit") return ResearchPilot.Fit(args[1],args[2],args[3],args[4]);
if (args.Length == 5 && args[0] == "--evaluate") return ResearchPilot.Evaluate(args[1],args[2],args[3],args[4]);
if (args.Length != 2) { Console.Error.WriteLine("Usage: <locked-replay-manifest.json> <new-local-output-directory>; --fit <manifest> <replay-dir> <hmm-report> <new-output>; --evaluate <manifest> <replay-dir> <artifact> <new-output>"); return 2; }
try
{
    var input = File.ReadAllBytes(args[0]);
    var manifest = JsonSerializer.Deserialize<Manifest>(input, json) ?? throw new ArgumentException("Missing manifest.");
    manifest.Validate();
    if (manifest.Schema != "HMM-C2-Pilot/v1" || manifest.Availability != "SimulatedClosePlusOneSecond"
        || manifest.Sessions.Length == 0 || Directory.Exists(args[1])) throw new ArgumentException("Locked manifest and fresh output directory required.");
    Directory.CreateDirectory(args[1]);
    File.WriteAllBytes(Path.Combine(args[1], "locked-manifest.json"), input);
    var results = new List<object>();
    foreach (var s in manifest.Sessions)
    {
        if (s.CalendarEvidence.Length == 0) throw new InvalidDataException("Calendar evidence required.");
        var path = Path.Combine(manifest.InputRoot, s.Date.ToString("yyyy-MM-dd"));
        if (MarketReplay.Hash(Path.Combine(path, "trades-all.csv")) != s.TickSha256
            || MarketReplay.Hash(Path.Combine(path, "warmup-bars.csv")) != s.WarmupSha256)
            throw new InvalidDataException("Locked input hash changed.");
        var replay = MarketReplay.Run(path, s.Date, s.Contract, s.Instrument, s.StartNs, s.OpenNs, s.CutoffNs, s.EndNs);
        File.WriteAllText(Path.Combine(args[1], $"{s.Date:yyyy-MM-dd}.json"), JsonSerializer.Serialize(replay, json));
        results.Add(new { s.Date, s.Role, replay.SourceRows, Events = replay.Events.Count, Waves = replay.Waves.Count,
            replay.InitializationSeeds, replay.TickHash, replay.WarmupHash });
        Console.WriteLine($"{s.Date:yyyy-MM-dd}: replayed {replay.SourceRows} original rows, {replay.Events.Count} accepted events.");
    }
    File.WriteAllText(Path.Combine(args[1], "replay-summary.json"), JsonSerializer.Serialize(new { ResearchOnly = true,
        Status = "Replayed", ManifestSha256 = MarketReplay.Hash(args[0]), Sessions = results }, json));
    return 0;
}
catch (Exception error) when (error is ArgumentException or InvalidDataException or IOException or JsonException or ArithmeticException)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new { ResearchOnly = true, Status = "ReplayBlocked", Error = error.Message }, json));
    return 1;
}

