using Cassandra;
using Cassandra.Serialization;
using System.Text.Json;
using System.Text.RegularExpressions;
using TomasAI.IFM.Storage.Migrations.RawTrades;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.Schema;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;

if (args.Length != 4 || args[3] != "--writers-stopped" || !Regex.IsMatch(args[2], "^[a-z][a-z0-9_]*$"))
    throw new ArgumentException("Usage: RawTradeSchemaMigration HOST PORT KEYSPACE --writers-stopped. Original tables are retained.");
var settings = new DbConnectionSettings().Add(TradeTickQuoteDbContext.TradeTickQuoteDbConnection,
    $"Contact Points={args[0]};Port={int.Parse(args[1])};Default Keyspace={args[2]}", "System.Data.ScyllaDb");
await new TradeTickQuoteSchemaDb(settings, NullLogger<DbProvider>.Instance).CreateAllAsync();
using var cluster = Cluster.Builder().AddContactPoint(args[0]).WithPort(int.Parse(args[1]))
    .WithTypeSerializers(new TypeSerializerDefinitions().Define(new MigrationTradeUdtSerializer())).Build();
using var session = await cluster.ConnectAsync(args[2]);
Console.WriteLine(JsonSerializer.Serialize(await RawTradeSchemaMigration.CopyAsync(session, true)));
