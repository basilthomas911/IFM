using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.Control;

// Explicit, cold preparation only. Existing inputs and completed results are immutable.
if (args.Length != 5)
    throw new ArgumentException("payload configuration presentation new-output-directory next-prepared-revision");
var output = Path.GetFullPath(args[3]);
if (Directory.Exists(output)) throw new IOException("Existing preparation output is preserved.");
var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
options.Converters.Add(new JsonStringEnumConverter());
var payload = JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(File.ReadAllBytes(args[0]), options)
    ?? throw new InvalidDataException("Prepared payload required.");
var saved = JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(File.ReadAllBytes(args[1]), options)
    ?? throw new InvalidDataException("Saved configuration required.");
var presentation = JsonSerializer.Deserialize<BacktestingPreparedPresentationHistory>(File.ReadAllBytes(args[2]), options)
    ?? throw new InvalidDataException("Prepared presentation required.");
var revision = long.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture);
if (revision != saved.Definition.Revision + 1 || saved.SelectedSessionDate != payload.SessionDate)
    throw new InvalidDataException("The next immutable revision of the same selected session is required.");
var updated = payload with { PresentationHistory = presentation };
var bytes = BacktestingPreparedPayloadEncoding.Encode(updated);
var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
var configuration = saved with {
    Definition = saved.Definition with { Revision = revision },
    Sessions = saved.Sessions.Select(s => s.SessionDate == payload.SessionDate ? s with { PayloadSha256 = sha } : s).ToImmutableArray()
};
BacktestingPreparedConfigurationValidation.Definition(configuration.Definition);
BacktestingPreparedConfigurationValidation.Payload(updated, configuration.Definition);
using var before = JsonDocument.Parse(BacktestingPreparedPayloadEncoding.Encode(payload));
using var after = JsonDocument.Parse(bytes);
foreach (var property in before.RootElement.EnumerateObject())
    if (property.Name != nameof(BacktestingPreparedSessionPayload.PresentationHistory) &&
        !JsonElement.DeepEquals(property.Value, after.RootElement.GetProperty(property.Name)))
        throw new InvalidDataException("Unexpected strategy/source/financial change: " + property.Name);
if (bytes.Length > configuration.Definition.Limits.MaximumPreparedBytes)
    throw new InvalidDataException("Presentation exceeds the saved profile's explicit prepared-data capacity.");
Directory.CreateDirectory(output);
File.WriteAllBytes(Path.Combine(output, "prepared-session.json"), bytes);
File.WriteAllBytes(Path.Combine(output, "configuration.json"), JsonSerializer.SerializeToUtf8Bytes(configuration));
string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
var receipt = new {
    Schema = "IFM.Backtesting.PresentationOnlyPreparedRevision.v1", Passed = true,
    configuration.Definition.ProfileId, PreviousRevision = saved.Definition.Revision, PreparedRevision = revision,
    payload.SessionDate, PayloadSha256 = sha, PayloadBytes = bytes.Length,
    OriginalPayload = Path.GetFullPath(args[0]), OriginalPayloadSha256 = Hash(args[0]),
    OriginalConfigurationSha256 = Hash(args[1]), PresentationSha256 = Hash(args[2]),
    OnlyPresentationHistoryChanged = true, StrategyInputsAndFinancialPoliciesUnchanged = true,
    DatabaseWrites = false, FinancialExecution = false, PreparationExplicit = true
};
File.WriteAllBytes(Path.Combine(output, "presentation-binding-proof.json"),
    JsonSerializer.SerializeToUtf8Bytes(receipt, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(receipt));
