using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using TomasAI.IFM.Application.Storage.TradeDb.Schema;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Framework.Serialization;

namespace IFM.TradeFixtureIsolation;

public sealed record FixtureTable(string Name, string[] Rows);
public sealed record FixtureIsolationReceipt(Guid OperationId, string Source, string Archive, string EvidenceHash,
    int PortfolioId, int TradeId, DateTime CorrectedAtUtc, FixtureTable[] Originals);

/// <summary>Offline, copy-before-detach isolation of projection-only synthetic storage fixtures.</summary>
public static class FixtureIsolation
{
    static readonly string[] Tables = ["trade_order","order_execution","order_execution_fill","established_trade",
        "established_trade_history","strategy_position_current","strategy_position_history","open_position_route","open_position_route_recovery"];
    static readonly MessagePackBinarySerializer Serializer = MessagePackBinarySerializer.Shared;

    public static void ValidateEndpoints(string source, string archive)
    {
        var s = new NpgsqlConnectionStringBuilder(source); var a = new NpgsqlConnectionStringBuilder(archive);
        if (s.Host is not ("localhost" or "127.0.0.1") || a.Host is not ("localhost" or "127.0.0.1") ||
            s.Database is null || a.Database is null ||
            !(s.Database == "ifm_application_development" || s.Database.StartsWith("ifm_storagetradeflow_",StringComparison.Ordinal)) ||
            !a.Database.StartsWith("ifm_fixture_archive_",StringComparison.Ordinal) || s.Database == a.Database)
            throw new InvalidDataException("Distinct local development/test source and dedicated fixture archive databases are required.");
    }
    static string Identity(NpgsqlConnection c) => $"{c.Host}:{c.Port}/{c.Database}";
    static string Predicate(string table) => table switch {
        "order_execution_fill" => "executionattemptid IN (SELECT executionattemptid FROM trade.order_execution WHERE portfolioid=$1)",
        "strategy_position_history" => "positionid IN (SELECT positionid FROM trade.strategy_position_current WHERE portfolioid=$1)",
        _ => "portfolioid=$1"
    };
    static NpgsqlCommand Command(NpgsqlConnection c,NpgsqlTransaction? tx,string sql,params object[] args)
    {
        var cmd=new NpgsqlCommand(sql,c,tx);
        foreach(var a in args)cmd.Parameters.Add(new NpgsqlParameter { Value=a });
        return cmd;
    }
    static async Task Execute(NpgsqlConnection c,NpgsqlTransaction? tx,string sql,params object[] args)
    { await using var cmd=Command(c,tx,sql,args); await cmd.ExecuteNonQueryAsync(); }
    static async Task<object?> Scalar(NpgsqlConnection c,NpgsqlTransaction? tx,string sql,params object[] args)
    { await using var cmd=Command(c,tx,sql,args); return await cmd.ExecuteScalarAsync(); }
    static async Task<bool> Exists(NpgsqlConnection c,NpgsqlTransaction? tx,string name)
        => await Scalar(c,tx,"SELECT to_regclass($1)::text",name) is string;
    static async Task<FixtureTable[]> Snapshot(NpgsqlConnection c,NpgsqlTransaction tx,int portfolio)
    {
        var result=new List<FixtureTable>();
        foreach(var table in Tables) {
            await using var cmd=Command(c,tx,$"SELECT row_to_json(t)::text FROM trade.{table} t WHERE {Predicate(table)} ORDER BY row_to_json(t)::text",portfolio);
            await using var reader=await cmd.ExecuteReaderAsync();var rows=new List<string>();
            while(await reader.ReadAsync())rows.Add(reader.GetString(0));
            result.Add(new(table,rows.ToArray()));
        }
        return result.ToArray();
    }
    public static string Hash(FixtureTable[] rows) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rows)));
    static T Payload<T>(FixtureTable[] rows,string table) {
        var row=JsonNode.Parse(rows.Single(x=>x.Name==table).Rows.Single())!;
        return Serializer.Deserialize<T>(Convert.FromHexString(row["payload"]!.GetValue<string>()[2..]));
    }
    static JsonObject Row(FixtureTable[] rows,string table)=>JsonNode.Parse(rows.Single(x=>x.Name==table).Rows.Single())!.AsObject();
    static string Bytes<T>(T value)=>"\\x"+Convert.ToHexString(Serializer.Serialize(value));
    static async Task Insert(NpgsqlConnection c,NpgsqlTransaction tx,string table,string row)
        => await Execute(c,tx,$"INSERT INTO trade.{table} SELECT * FROM json_populate_record(NULL::trade.{table},$1::json)",row);

    public static async Task<FixtureIsolationReceipt> RunAsync(string source,string archive,int portfolio,int tradeId,
        bool apply,string? expectedHash=null,Action? afterArchiveCommit=null)
    {
        ValidateEndpoints(source,archive);
        await using var s=new NpgsqlConnection(source);await s.OpenAsync();
        await using var a=new NpgsqlConnection(archive);await a.OpenAsync();
        await using var tx=await s.BeginTransactionAsync(IsolationLevel.Serializable);
        await Execute(s,tx,"SELECT pg_advisory_xact_lock($1)",(long)portfolio);
        // Lock all involved projections before collecting evidence; no actor/event stream is rewritten.
        await Execute(s,tx,"LOCK TABLE "+string.Join(",",Tables.Select(t=>"trade."+t))+" IN SHARE ROW EXCLUSIVE MODE");
        if(await Exists(s,tx,"trade.fixture_isolation_receipt")) {
            var saved=await Scalar(s,tx,"SELECT receipt::text FROM trade.fixture_isolation_receipt WHERE portfolio_id=$1 AND trade_id=$2",portfolio,tradeId);
            if(saved is string json) {
                var receipt=JsonSerializer.Deserialize<FixtureIsolationReceipt>(json)!;
                if(receipt.Archive!=Identity(a) || (await Snapshot(s,tx,portfolio)).Any(t=>t.Rows.Length!=0))throw new InvalidDataException("Detached fixture changed or archive identity differs.");
                await VerifyArchive(a,receipt);return receipt;
            }
        }
        if(await Exists(s,tx,"portfolio_financial.ledger_book") && Convert.ToInt64(await Scalar(s,tx,
            "SELECT count(*) FROM portfolio_financial.ledger_book WHERE portfolio_id=$1",portfolio))!=0)
            throw new InvalidDataException("A financial book exists; fixture isolation cannot alter trading accounts.");
        if(await Exists(s,tx,"event_stream_id") && Convert.ToInt64(await Scalar(s,tx,
            "SELECT count(*) FROM event_stream_id WHERE eventstream LIKE $1","%"+portfolio+"%"))!=0)
            throw new InvalidDataException("Source events exist; projection-only fixture isolation is forbidden.");
        if(await Exists(s,tx,"portfolio.accepted_trade_order") && Convert.ToInt64(await Scalar(s,tx,
            "SELECT count(*) FROM portfolio.accepted_trade_order WHERE portfolio_id=$1",portfolio))!=0)
            throw new InvalidDataException("Accepted Portfolio orders exist; this is not an isolated storage fixture.");
        // Refuse any additional scoped rows that the explicit copy/delete allowlist would miss.
        await using(var cmd=Command(s,tx,"SELECT tablename FROM pg_tables WHERE schemaname='trade' AND tablename NOT IN (SELECT unnest($1::text[])) AND tablename IN (SELECT table_name FROM information_schema.columns WHERE table_schema='trade' AND column_name='portfolioid')",(object)Tables)) {
            var extra=new List<string>();await using(var reader=await cmd.ExecuteReaderAsync())while(await reader.ReadAsync())extra.Add(reader.GetString(0));
            foreach(var table in extra)if(Convert.ToInt64(await Scalar(s,tx,$"SELECT count(*) FROM trade.\"{table.Replace("\"","\"\"")}\" WHERE portfolioid=$1",portfolio))!=0)
                throw new InvalidDataException("Additional fixture projection requires explicit archival: "+table);
        }
        var originals=await Snapshot(s,tx,portfolio);var hash=Hash(originals);
        var trade=Payload<EstablishedTradeDefinition>(originals,"established_trade");
        if(trade.Id.PortfolioId!=portfolio || trade.Id.TradeId!=tradeId)throw new InvalidDataException("Unexpected fixture identity.");
        var at=DateTime.UtcNow;
        var corrected=FixtureCorrection.Correct(Payload<TradeOrderDefinition>(originals,"trade_order"),
            Payload<OrderExecutionDefinition>(originals,"order_execution"),trade,Payload<StrategyPositionSnapshot>(originals,"strategy_position_current"),at);
        var receiptNew=new FixtureIsolationReceipt(new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(Identity(s)+":"+hash))[..16]),Identity(s),Identity(a),hash,portfolio,tradeId,at,originals);
        if(!apply)return receiptNew;
        if(expectedHash!=hash)throw new InvalidDataException("Source evidence changed or an explicit preview hash was not supplied.");
        await Execute(a,null,TradeSchemaDb.CreateStatement);
        await Execute(a,null,"CREATE SCHEMA IF NOT EXISTS fixture_archive; CREATE TABLE IF NOT EXISTS fixture_archive.operation(operation_id uuid PRIMARY KEY,portfolio_id int NOT NULL,trade_id int NOT NULL,receipt jsonb NOT NULL,UNIQUE(portfolio_id,trade_id));");
        var previous=await Scalar(a,null,"SELECT receipt::text FROM fixture_archive.operation WHERE portfolio_id=$1 AND trade_id=$2",portfolio,tradeId);
        if(previous is string prior) {
            receiptNew=JsonSerializer.Deserialize<FixtureIsolationReceipt>(prior)!;
            if(receiptNew.EvidenceHash!=hash || receiptNew.Source!=Identity(s))throw new InvalidDataException("Archive already contains different evidence.");
        } else {
            await using var targetTx=await a.BeginTransactionAsync();
            foreach(var t in originals)foreach(var row in t.Rows)await Insert(a,targetTx,t.Name,row);
            var orderRow=Row(originals,"trade_order");orderRow["revision"]=corrected.Order.Revision;
            // The old definition hash is part of retained evidence. The corrected intent gets a new hash.
            var order=corrected.Order with{DefinitionHash=Convert.ToHexString(SHA256.HashData(Serializer.Serialize(corrected.Order with{DefinitionHash=string.Empty})))};
            orderRow["definitionhash"]=order.DefinitionHash;orderRow["payload"]=Bytes(order);orderRow["updatedatutc"]=at;
            await Replace(a,targetTx,"trade_order",portfolio,orderRow);
            var execution=Row(originals,"order_execution");execution["payload"]=Bytes(corrected.Execution with{Order=order,OrderRevision=order.Revision});
            await Replace(a,targetTx,"order_execution",portfolio,execution);
            var established=Row(originals,"established_trade");established["evidencerevision"]=corrected.Trade.EvidenceRevision;established["payload"]=Bytes(corrected.Trade);
            await Replace(a,targetTx,"established_trade",portfolio,established);
            var history=Row(originals,"established_trade_history");history["evidencerevision"]=corrected.Trade.EvidenceRevision;history["payload"]=Bytes(corrected.Trade);
            await Insert(a,targetTx,"established_trade_history",history.ToJsonString());
            var position=Row(originals,"strategy_position_current");position["positionsequence"]=corrected.Position.PositionSequence;position["routegeneration"]=corrected.Position.RouteGeneration;
            position["isopen"]=true;position["asofutc"]=at;position["payload"]=Bytes(corrected.Position);
            await Replace(a,targetTx,"strategy_position_current",portfolio,position);
            await Execute(a,targetTx,"INSERT INTO trade.strategy_position_history(positionid,asofutc,positionsequence,phase,payload,projection_sequence) VALUES($1,$2,$3,$4,$5,$3)",
                corrected.Position.Id.PositionId,at,corrected.Position.PositionSequence,corrected.Position.Phase.ToString(),Serializer.Serialize(corrected.Position));
            // Retained routes are evidence only; the isolated fixture has no live quote consumers.
            await Execute(a,targetTx,"DELETE FROM trade.open_position_route WHERE portfolioid=$1",portfolio);
            await Execute(a,targetTx,"DELETE FROM trade.open_position_route_recovery WHERE portfolioid=$1",portfolio);
            await Execute(a,targetTx,"INSERT INTO fixture_archive.operation VALUES($1,$2,$3,$4::jsonb)",receiptNew.OperationId,portfolio,tradeId,JsonSerializer.Serialize(receiptNew));
            await targetTx.CommitAsync();
        }
        await VerifyArchive(a,receiptNew);
        afterArchiveCommit?.Invoke(); // Fault-injection seam: an archive commit must never imply source removal.
        if(Hash(await Snapshot(s,tx,portfolio))!=hash)throw new InvalidDataException("Source changed during archive verification.");
        // Dependent rows must be detached while their scope joins still exist.
        foreach(var table in new[]{"order_execution_fill","strategy_position_history","open_position_route","open_position_route_recovery","established_trade_history","established_trade","strategy_position_current","order_execution","trade_order"})
            await Execute(s,tx,$"DELETE FROM trade.{table} WHERE {Predicate(table)}",portfolio);
        await Execute(s,tx,"CREATE TABLE IF NOT EXISTS trade.fixture_isolation_receipt(portfolio_id int NOT NULL,trade_id int NOT NULL,receipt jsonb NOT NULL,PRIMARY KEY(portfolio_id,trade_id));");
        await Execute(s,tx,"INSERT INTO trade.fixture_isolation_receipt VALUES($1,$2,$3::jsonb)",portfolio,tradeId,JsonSerializer.Serialize(receiptNew));
        await tx.CommitAsync();return receiptNew;
    }
    static async Task Replace(NpgsqlConnection c,NpgsqlTransaction tx,string table,int portfolio,JsonObject row) {
        await Execute(c,tx,$"DELETE FROM trade.{table} WHERE portfolioid=$1",portfolio);await Insert(c,tx,table,row.ToJsonString());
    }
    static async Task VerifyArchive(NpgsqlConnection c,FixtureIsolationReceipt receipt) {
        var json=(string?)await Scalar(c,null,"SELECT receipt::text FROM fixture_archive.operation WHERE operation_id=$1",receipt.OperationId)
            ??throw new InvalidDataException("Committed archive receipt missing.");
        var stored=JsonSerializer.Deserialize<FixtureIsolationReceipt>(json)!;
        if(Hash(stored.Originals)!=receipt.EvidenceHash || stored.EvidenceHash!=receipt.EvidenceHash || stored.Source!=receipt.Source || stored.Archive!=Identity(c))
            throw new InvalidDataException("Archive evidence failed integrity verification.");
        var expected=FixtureCorrection.Correct(Payload<TradeOrderDefinition>(stored.Originals,"trade_order"),
            Payload<OrderExecutionDefinition>(stored.Originals,"order_execution"),Payload<EstablishedTradeDefinition>(stored.Originals,"established_trade"),
            Payload<StrategyPositionSnapshot>(stored.Originals,"strategy_position_current"),stored.CorrectedAtUtc);
        var expectedOrder=expected.Order with{DefinitionHash=Convert.ToHexString(SHA256.HashData(Serializer.Serialize(expected.Order with{DefinitionHash=string.Empty})))};
        var expectedPayloads=new Dictionary<string,byte[]> {
            ["trade_order"]=Serializer.Serialize(expectedOrder),
            ["order_execution"]=Serializer.Serialize(expected.Execution with{Order=expectedOrder,OrderRevision=expectedOrder.Revision}),
            ["established_trade"]=Serializer.Serialize(expected.Trade),["strategy_position_current"]=Serializer.Serialize(expected.Position)
        };
        foreach(var pair in expectedPayloads) {
            var actual=(byte[]?)await Scalar(c,null,$"SELECT payload FROM trade.{pair.Key} WHERE portfolioid=$1",receipt.PortfolioId);
            if(actual is null || !actual.AsSpan().SequenceEqual(pair.Value))throw new InvalidDataException("Corrected archive payload differs from retained evidence: "+pair.Key);
        }
        foreach(var name in new[]{"established_trade","strategy_position_current"}) {
            var payload=(byte[]?)await Scalar(c,null,$"SELECT payload FROM trade.{name} WHERE portfolioid=$1 AND tradeid=$2",receipt.PortfolioId,receipt.TradeId)
                ??throw new InvalidDataException("Corrected archive projection missing.");
            if(name=="established_trade") {
                var t=Serializer.Deserialize<EstablishedTradeDefinition>(payload);
                if(t.Legs.Single().CashMultiplier!=50 || t.Legs[0].ContractId!=$"ES-{receipt.PortfolioId}" || t.OpeningValue!=t.OriginalFills[0].Price*t.OriginalFills[0].SignedQuantity*50)
                    throw new InvalidDataException("Corrected archive trade failed verification.");
            } else {
                var p=Serializer.Deserialize<StrategyPositionSnapshot>(payload);
                if(p.ContractCashMultiplier!=50 || p.Legs.Single().CashMultiplier!=50 || p.Legs[0].ContractId!=$"ES-{receipt.PortfolioId}" || !p.IsOpen)
                    throw new InvalidDataException("Corrected archive position failed verification.");
            }
        }
        // Verify every original retained history row and execution fill by exact JSON value.
        foreach(var t in stored.Originals.Where(t=>t.Name is "established_trade_history" or "strategy_position_history" or "order_execution_fill"))
            foreach(var row in t.Rows)if(Convert.ToInt64(await Scalar(c,null,$"SELECT count(*) FROM trade.{t.Name} t WHERE to_jsonb(t)=$1::jsonb",row))!=1)
                throw new InvalidDataException("Original history/fill row is absent from archive.");
    }
}
