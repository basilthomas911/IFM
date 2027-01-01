using System.Diagnostics;
using System.Security.Cryptography;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;

// Offline qualification only: explicit existing file, no credentials, database, API server or provider configuration.
if (args.Length != 2) throw new ArgumentException("Usage: FileArchiveQualification <candidate-native-dll> <existing-December23-MBP1-file>");
var library = Path.GetFullPath(args[0]); var path = Path.GetFullPath(args[1]);
using (var input = File.OpenRead(path))
    if (Convert.ToHexString(SHA256.HashData(input)) != "8E58514B6E76988CB50B64EA9956CC1ABA4E5F7C8E11C0E429A084CF92250381")
        throw new InvalidDataException("Genuine fixture differs from its original acquisition receipt.");
var watch = Stopwatch.StartNew();
await using var runtime = new NativeMarketDataRuntime(library, 2);
const uint instrument = 42140878; const ushort publisher = 1; // Exact fixture mapping, verified on every decoded observation.
const long start = 1766499900000000000;
var scope = new RawArchiveScope("ES20260320", new DateOnly(2025, 12, 23), start, start + 2_000_000_000);
var source = new RawDbnArchiveFile("original-ESH6-20251223", path, new FileInfo(path).Length,
    "GLBX.MDP3", 1, instrument, publisher, start, 1766523900000000000, scope.ContractId, TickIdBase: 1_000_000);
var decoderCalls = 0;
var prepared = await new NativeDbnRawArchiveLoader((input, dataset, sourceId, schema, budget, token) =>
{
    decoderCalls++; return runtime.ReadReplayMbpAsync(input, dataset, sourceId, schema, budget, token);
}, [source], TimeSpan.FromSeconds(90), 100_000).LoadAsync(scope);
if (prepared.Records.Count == 0 || !prepared.HasTradeCoverage || !prepared.HasQuoteCoverage)
    throw new InvalidDataException("The genuine selected scope did not prepare.");
var preparedLoads = 0;
var reader = await PreparedRawArchiveReader.CreateAsync(new Prepared(prepared, () => preparedLoads++), scope, scope.SessionEndNs);
var trades = await reader.GetRawFuturesTradeWindowAsync(scope.ContractId, scope.ValueDate, new(14, 25), new TimeOnly(14, 25, 1).Add(TimeSpan.FromTicks(9_999_999)));
if (trades.Count != prepared.Records.Count(row => row.Trade is not null)) throw new InvalidDataException("Raw window lost original trades.");
var repeat = reader.WithEvaluationCutoff(scope.SessionEndNs);
var repeated = await repeat.GetRawFuturesTradeWindowAsync(scope.ContractId, scope.ValueDate, new(14, 25), new TimeOnly(14, 25, 1).Add(TimeSpan.FromTicks(9_999_999)));
if (!trades.SequenceEqual(repeated) || decoderCalls != 1 || preparedLoads != 1) throw new InvalidDataException("Repeat did not reuse prepared input.");
var last = await repeat.GetLastFuturesTickDataAsync(scope.ContractId, scope.ValueDate);
if (trades.Count > 0 && last?.IsValid != true) throw new InvalidDataException("Mapped latest tick is invalid.");
Console.WriteLine($"PASS genuine MBP1; records={prepared.Records.Count}; trades={trades.Count}; instrument={instrument}; publisher={publisher}; sourceLoads={decoderCalls}; preparedLoads={preparedLoads}; elapsedSeconds={watch.Elapsed.TotalSeconds:F3}; noNetwork=true; noDatabase=true");
sealed class Prepared(RawArchivePreparedData data, Action loaded) : IRawArchiveLoader
{
    public Task<RawArchivePreparedData> LoadAsync(RawArchiveScope scope, CancellationToken token = default)
    { token.ThrowIfCancellationRequested(); loaded(); return Task.FromResult(data); }
}
