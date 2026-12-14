using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesBbSignal.Command.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Framework.Serialization;

if (args.Length is not (2 or 3)) throw new ArgumentException("Expected input JSON, output JSON and optional --native-control.");
var inputBytes = File.ReadAllBytes(args[0]);
var text = JsonSerializer.Deserialize<string[]>(inputBytes)!;
var values = text.Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
var decimals = text.Select(x => decimal.Parse(x, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
string D(decimal value) => value.ToString("G29", CultureInfo.InvariantCulture);
string F(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

// Calls the actual accumulator boundary, avoiding a duplicated test implementation.
var sd = typeof(FuturesBbAccumulator).GetMethod("PopulationStandardDeviation", BindingFlags.Static | BindingFlags.NonPublic)!;
var deviations = Enumerable.Range(2, decimals.Length - 1)
    .Select(n => (decimal)sd.Invoke(null, [decimals.Take(n).ToArray()])!).ToArray();
var pressures = values.SelectMany(activity => new[] { -1, 1 }.SelectMany(wave => new[] { -1, 1 }
    .SelectMany(trade => new[] { .1, Math.BitIncrement(.1), .5, Math.BitIncrement(.5) }
        .Select(efficiency => EsDailyCalculations.FailureConditionedPressure(new(wave, trade, true, true, activity, efficiency, .5)))))).ToArray();
var cutoffs = new EsDailyGuardCutoffs(.75, .4, .8, 1.2, .6);
var morning = values.Select(x => EsDailyCalculations.MorningFraction(new(x, x, x, x), cutoffs, .6)).ToArray();
var quantiles = new[] { 0d, .4, .6, .8, 1d }.Select(q => F(EsDailyCalculations.LinearQuantile(values, q))).ToArray();
var serializer = new MessagePackBinarySerializer();
var wire = serializer.Serialize(deviations)!;
var roundTrip = serializer.Deserialize<decimal[]>(wire)!;
if (!roundTrip.SequenceEqual(deviations)) throw new InvalidDataException("MessagePack round-trip changed numerical values.");

var result = new
{
    Runtime = new { Framework = RuntimeInformation.FrameworkDescription, Version = Environment.Version.ToString(),
        Target = AppContext.TargetFrameworkName, CoreLib = typeof(object).Assembly.Location },
    InputSha256 = Hash(inputBytes),
    Core = new { BollingerStandardDeviations = deviations.Select(D), PressureDecisions = pressures,
        MorningFractions = morning, Quantiles = quantiles, MessagePackSha256 = Hash(wire), MessagePackBase64 = Convert.ToBase64String(wire) },
    ModelCompatibility = ModelProbe.Capture(decimals),
    IronCondorCompatibility = IronCondorProbe.Capture(),
    ConversionCompatibility = args.Length == 3 && args[2] == "--native-control" ? null : ConversionProbe.Capture(),
    Diagnostics = new { DoubleToDecimal = values.Select(x => D((decimal)x)),
        DoubleRoundToTwoAway = values.Select(x => F(Math.Round(x, 2, MidpointRounding.AwayFromZero))) }
};
File.WriteAllText(args[1], JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"{RuntimeInformation.FrameworkDescription}: {values.Length} inputs; {pressures.Length} strategy decisions; {deviations.Length} accumulator outputs.");
