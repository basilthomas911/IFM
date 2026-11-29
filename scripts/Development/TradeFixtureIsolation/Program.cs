using System.Text.Json;
using IFM.TradeFixtureIsolation;
using TomasAI.IFM.Framework.Storage.Postgres;

var source=Environment.GetEnvironmentVariable("IFM_FIXTURE_ISOLATION_SOURCE")??throw new InvalidOperationException("Source connection is required.");
var archive=Environment.GetEnvironmentVariable("IFM_FIXTURE_ISOLATION_ARCHIVE")??throw new InvalidOperationException("Archive connection is required.");
var output=Path.GetFullPath(args.Single(x=>x.StartsWith("--output=",StringComparison.Ordinal)).Split('=',2)[1]);
var hash=args.SingleOrDefault(x=>x.StartsWith("--expected-hash=",StringComparison.Ordinal))?.Split('=',2)[1];
var receipt=await FixtureIsolation.RunAsync(PostgresObjectDataRepositoryConnection.ResolveHostConnectionString(source),
    PostgresObjectDataRepositoryConnection.ResolveHostConnectionString(archive),759050,759053,args.Contains("--apply"),hash);
Directory.CreateDirectory(output);
await File.WriteAllTextAsync(Path.Combine(output,args.Contains("--apply")?"isolation-receipt.json":"isolation-preview.json"),JsonSerializer.Serialize(receipt,new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine($"Fixture {receipt.TradeId}: evidence {receipt.EvidenceHash}; rows {receipt.Originals.Sum(t=>t.Rows.Length)}; archive {receipt.Archive}; apply={args.Contains("--apply")}.");
