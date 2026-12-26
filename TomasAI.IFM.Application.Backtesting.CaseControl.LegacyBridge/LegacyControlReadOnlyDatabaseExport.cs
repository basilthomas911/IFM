using System.Data;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Npgsql;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
/// <summary>Reads ONLY a root-approved isolated copy of the actual dedicated control database. No DDL, writes, event replay or worker activation.</summary>
public static class LegacyControlReadOnlyDatabaseExport
{
    internal const string ControlStreamEventQuery = "WITH control_streams AS (SELECT eventstreamid FROM public.event_stream_id WHERE eventstream LIKE 'Command.SystemAdminBacktestingRunCommand.%' UNION SELECT e.eventstreamid FROM public.event_log e JOIN public.event_name_id n USING(eventnameid) WHERE n.eventname LIKE 'SystemAdminBacktestingRun%' UNION SELECT orphan.eventstreamid FROM public.event_log orphan LEFT JOIN public.event_name_id metadata ON metadata.eventnameid=orphan.eventnameid LEFT JOIN public.event_stream_id streams ON streams.eventstreamid=orphan.eventstreamid WHERE metadata.eventnameid IS NULL OR streams.eventstreamid IS NULL) SELECT e.eventversion,e.streamversion,e.commandid,n.eventname,n.eventtypename,e.eventpayload,e.eventstreamid,s.eventstream FROM public.event_log e LEFT JOIN public.event_name_id n USING(eventnameid) LEFT JOIN public.event_stream_id s USING(eventstreamid) JOIN control_streams selected USING(eventstreamid) ORDER BY e.eventstreamid,e.streamversion";
    public static async Task<JsonObject> ExportAsync(string connectionString,string expectedInfrastructureInstance,CancellationToken token,string? expectedDataDirectory=null,string? expectedSystemIdentifier=null)
    {
        var settings=new NpgsqlConnectionStringBuilder(connectionString);
        if(settings.Host!="127.0.0.1"||settings.Port<10000||settings.Database!="ifm_backtest_control"||string.IsNullOrWhiteSpace(expectedInfrastructureInstance))throw new InvalidOperationException("LEGACY.EXPORT.ISOLATED_DEDICATED_DATABASE_REQUIRED");
        settings.Pooling=false;settings.ApplicationName="IFM.W03.LegacyReadOnlyExport.v1";settings.Timeout=10;settings.CommandTimeout=15;settings.IncludeErrorDetail=false;
        await using var connection=new NpgsqlConnection(settings.ConnectionString);await connection.OpenAsync(token);await using var transaction=await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await using(var guard=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = 10000",connection,transaction))await guard.ExecuteNonQueryAsync(token);
        await using(var guard=new NpgsqlCommand("SELECT current_database(), current_setting('transaction_read_only'), current_setting('server_version_num'), current_setting('data_directory')",connection,transaction))
        await using(var result=await guard.ExecuteReaderAsync(token)){await result.ReadAsync(token);if(result.GetString(0)!="ifm_backtest_control"||result.GetString(1)!="on"||!result.GetString(2).StartsWith("17",StringComparison.Ordinal))throw new InvalidOperationException("LEGACY.EXPORT.READ_ONLY_VERSION_GUARD");if(expectedDataDirectory is not null&&result.GetString(3)!=expectedDataDirectory)throw new InvalidOperationException("LEGACY.EXPORT.COPIED_DATA_DIRECTORY_MISMATCH");}
        string systemIdentifier;
        await using(var identity=new NpgsqlCommand("SELECT system_identifier::text FROM pg_control_system()",connection,transaction))systemIdentifier=(string)(await identity.ExecuteScalarAsync(token))!;
        if(expectedSystemIdentifier is not null&&systemIdentifier!=expectedSystemIdentifier)throw new InvalidOperationException("LEGACY.EXPORT.COPIED_SYSTEM_IDENTIFIER_MISMATCH");
        const string schemaSql="SELECT jsonb_build_object('columns',(SELECT coalesce(jsonb_agg(to_jsonb(c) ORDER BY c.table_schema,c.table_name,c.ordinal_position),'[]'::jsonb) FROM information_schema.columns c WHERE (c.table_schema='backtesting_control' AND c.table_name IN ('run','current_run')) OR (c.table_schema='public' AND c.table_name IN ('event_log','event_name_id','event_stream_id','command_log'))),'indexes',(SELECT coalesce(jsonb_agg(to_jsonb(i) ORDER BY i.schemaname,i.tablename,i.indexname),'[]'::jsonb) FROM pg_catalog.pg_indexes i WHERE (i.schemaname='backtesting_control' AND i.tablename IN ('run','current_run')) OR (i.schemaname='public' AND i.tablename IN ('event_log','event_name_id','event_stream_id','command_log'))),'constraints',(SELECT coalesce(jsonb_agg(jsonb_build_object('schema',n.nspname,'table',t.relname,'name',k.conname,'type',k.contype,'definition',pg_catalog.pg_get_constraintdef(k.oid,true)) ORDER BY n.nspname,t.relname,k.conname),'[]'::jsonb) FROM pg_catalog.pg_constraint k JOIN pg_catalog.pg_class t ON t.oid=k.conrelid JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace WHERE (n.nspname='backtesting_control' AND t.relname IN ('run','current_run')) OR (n.nspname='public' AND t.relname IN ('event_log','event_name_id','event_stream_id','command_log'))))::text";
        string sourceSchemaJson;await using(var schema=new NpgsqlCommand(schemaSql,connection,transaction))sourceSchemaJson=(string)(await schema.ExecuteScalarAsync(token))!;
        var sourceSchemaSha256=Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sourceSchemaJson)));
        var rows=new JsonArray();var issues=new JsonArray();var decoder=new FrozenLegacyControlDecoder();
        await using(var query=new NpgsqlCommand("SELECT run_id,operation_id,generation,revision,stage,request_hash,infrastructure_instance,target_hash,evidence_hash,payload FROM backtesting_control.run ORDER BY operation_id",connection,transaction))
        await using(var reader=await query.ExecuteReaderAsync(token))
        while(await reader.ReadAsync(token))
        {
            if(rows.Count>=10000)throw new InvalidDataException("LEGACY.EXPORT.ROW_BOUND");
            var run=reader.GetGuid(0);var operation=reader.GetGuid(1);var generation=reader.GetInt64(2);var revision=reader.GetInt64(3);var stage=reader.GetString(4);var hash=reader.GetString(5);var instance=reader.GetString(6);var payload=(byte[])reader[9];TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.LegacyDecodedControlReceipt? decoded=null;
            try
            {
                decoded=decoder.Decode("MessagePack.BacktestingRun.Keys0To15.v1",payload);var canonical=JsonNode.Parse(decoded.CanonicalReceiptJson!)!;
                if(decoded.RunId!=run||decoded.OperationId!=operation||decoded.Generation!=generation||decoded.RequestSha256!=hash||decoded.Stage!=stage||instance!=expectedInfrastructureInstance||decoded.InfrastructureInstance!=instance||canonical["revision"]!.GetValue<long>()!=revision||canonical["targetRegistrySha256"]!.GetValue<string>()!=reader.GetString(7)||canonical["evidenceSha256"]!.GetValue<string>()!=reader.GetString(8))throw new InvalidDataException("LEGACY.EXPORT.SCALAR_OR_PAYLOAD_IDENTITY_MISMATCH");
            }
            catch(Exception error)when(error is not OperationCanceledException){issues.Add(new JsonObject{["kind"]="RunPayloadUnsupportedOrMismatch",["operationId"]=operation.ToString(),["diagnosticType"]=error.GetType().Name,["diagnostic"]=error is TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.ControlStoreException control?control.Code:error.Message});decoded=null;}

            rows.Add(new JsonObject{["runId"]=run.ToString(),["operationId"]=operation.ToString(),["generation"]=generation,["revision"]=revision,["stage"]=stage,["requestSha256"]=hash,["infrastructureInstance"]=instance,["targetRegistrySha256"]=reader.GetString(7),["evidenceSha256"]=reader.GetString(8),["codec"]="MessagePack.BacktestingRun.Keys0To15.v1",["originalPayloadBase64"]=Convert.ToBase64String(payload),["originalPayloadSha256"]=Convert.ToHexStringLower(SHA256.HashData(payload)),["canonicalFrozenNormalReceiptJson"]=decoded?.CanonicalReceiptJson,["normalCodecValidated"]=decoded is not null,["normalStateCanonicalSha256"]=decoded?.StateCanonicalSha256});
        }
        long count;await using(var query=new NpgsqlCommand("SELECT count(*) FROM backtesting_control.run",connection,transaction))count=(long)(await query.ExecuteScalarAsync(token))!;
        if(count!=rows.Count)throw new InvalidDataException("LEGACY.EXPORT.SNAPSHOT_COUNT_MISMATCH");
        var current=new JsonArray();await using(var query=new NpgsqlCommand("SELECT slot,run_id FROM backtesting_control.current_run ORDER BY slot",connection,transaction))
        await using(var reader=await query.ExecuteReaderAsync(token))while(await reader.ReadAsync(token)){if(current.Count>0||reader.GetInt32(0)!=1)throw new InvalidDataException("LEGACY.EXPORT.CURRENT_POINTER_INVALID");var run=reader.GetGuid(1);if(!rows.Any(row=>row!["runId"]!.GetValue<string>()==run.ToString()))throw new InvalidDataException("LEGACY.EXPORT.CURRENT_POINTER_DANGLING");current.Add(new JsonObject{["slot"]=1,["runId"]=run.ToString()});}
        var selectorProof=await VerifyControlStreamSelectorAsync(connection,transaction,token);
        if(rows.Count>0&&current.Count!=1)issues.Add(new JsonObject{["kind"]="CurrentPointerMissingForExistingHistory"});
        var events=new JsonArray();var latest=new Dictionary<Guid,LegacyDecodedControlEvent>();var streamRevisions=new Dictionary<long,long>();var accepted=new HashSet<Guid>();long totalPayloadBytes=0;
        await using(var query=new NpgsqlCommand(ControlStreamEventQuery,connection,transaction))
        await using(var reader=await query.ExecuteReaderAsync(token))while(await reader.ReadAsync(token))
        {
            if(events.Count>=100000)throw new InvalidDataException("LEGACY.EXPORT.JOURNAL_BOUND");
            var payload=(byte[])reader[5];totalPayloadBytes+=payload.Length;if(totalPayloadBytes>67108864)throw new InvalidDataException("LEGACY.EXPORT.JOURNAL_BYTE_BOUND");var eventVersion=reader.GetInt64(0);var streamRevision=reader.GetInt64(1);var command=reader.GetGuid(2);var name=reader.IsDBNull(3)?null:reader.GetString(3);var type=reader.IsDBNull(4)?null:reader.GetString(4);var stream=reader.IsDBNull(7)?null:reader.GetString(7);var streamId=reader.GetInt64(6);LegacyDecodedControlEvent? decoded=null;
            try
            {
                if(name is null||type is null||stream is null)throw new InvalidDataException("LEGACY.EXPORT.CONTROL_SOURCE_METADATA_MISSING");
                decoded=decoder.DecodeControlEvent(name,eventVersion,payload,type);
                if(decoded.CommandId!=command||decoded.Revision!=streamRevision||stream!="Command.SystemAdminBacktestingRunCommand."+decoded.RunId.ToString("N")||streamRevision!=streamRevisions.GetValueOrDefault(streamId)+1)throw new InvalidDataException("LEGACY.EXPORT.SOURCE_STREAM_REVISION_OR_COMMAND_MISMATCH");
                streamRevisions[streamId]=streamRevision;latest[decoded.RunId]=decoded;
                if(name=="SystemAdminBacktestingRunAcceptedEvent"&&!accepted.Add(decoded.StartOperationId))throw new InvalidDataException("LEGACY.EXPORT.DUPLICATE_ACCEPTED_OPERATION");
            }
            catch(Exception error)when(error is not OperationCanceledException){issues.Add(new JsonObject{["kind"]="ControlSourceJournalUnsupportedOrGap",["eventVersion"]=eventVersion,["commandId"]=command.ToString(),["diagnosticType"]=error.GetType().Name,["diagnostic"]=error.Message});decoded=null;}
            events.Add(new JsonObject{["eventVersion"]=eventVersion,["streamRevision"]=streamRevision,["streamId"]=streamId,["stream"]=stream,["commandId"]=command.ToString(),["eventName"]=name,["eventTypeName"]=type,["sourceCodec"]="MessagePack.ControlEventEnvelope.v1",["originalPayloadBase64"]=Convert.ToBase64String(payload),["originalPayloadSha256"]=Convert.ToHexStringLower(SHA256.HashData(payload)),["normalCodecValidated"]=decoded is not null,["runId"]=decoded?.RunId.ToString(),["startOperationId"]=decoded?.StartOperationId.ToString(),["canonicalFrozenNormalReceiptJson"]=decoded?.CanonicalReceiptJson,["normalStateCanonicalSha256"]=decoded?.StateCanonicalSha256});
        }
        foreach(var row in rows)
        {
            var run=Guid.Parse(row!["runId"]!.GetValue<string>());var operation=Guid.Parse(row["operationId"]!.GetValue<string>());
            if(!accepted.Contains(operation)||!latest.TryGetValue(run,out var source)||row["canonicalFrozenNormalReceiptJson"] is null||source.StateCanonicalSha256!=row["normalStateCanonicalSha256"]?.GetValue<string>()||!JsonNode.DeepEquals(JsonNode.Parse(source.CanonicalReceiptJson),JsonNode.Parse(row["canonicalFrozenNormalReceiptJson"]!.GetValue<string>())))issues.Add(new JsonObject{["kind"]="ProjectionMissingOrDifferentLatestSourceSnapshot",["runId"]=run.ToString(),["operationId"]=operation.ToString()});
        }
        foreach(var operation in accepted)if(!rows.Any(row=>row!["operationId"]!.GetValue<string>()==operation.ToString()))issues.Add(new JsonObject{["kind"]="AcceptedSourceOperationMissingFromRunProjection",["operationId"]=operation.ToString()});
        var commands=new JsonArray();
        await using(var query=new NpgsqlCommand("SELECT to_jsonb(c)::text FROM public.command_log c WHERE c.actorname='SystemAdminBacktestingRunCommand' OR c.commandname LIKE '%SystemAdminBacktestingRun%' ORDER BY c.commandid",connection,transaction))
        await using(var reader=await query.ExecuteReaderAsync(token))while(await reader.ReadAsync(token))
        {
            if(commands.Count>=100000)throw new InvalidDataException("LEGACY.EXPORT.COMMAND_BOUND");var raw=reader.GetString(0);var bytes=System.Text.Encoding.UTF8.GetBytes(raw);totalPayloadBytes+=bytes.Length;if(totalPayloadBytes>67108864)throw new InvalidDataException("LEGACY.EXPORT.JOURNAL_BYTE_BOUND");var value=JsonNode.Parse(raw)!;
            commands.Add(new JsonObject{["commandId"]=value["commandid"]!.DeepClone(),["commandStatus"]=value["commandstatus"]!.DeepClone(),["commandName"]=value["commandname"]!.DeepClone(),["sourceCodec"]="Json.ControlCommandLogRow.v1",["originalRowJson"]=raw,["originalRowSha256"]=Convert.ToHexStringLower(SHA256.HashData(bytes))});
        }
        await transaction.RollbackAsync(token);
        return new JsonObject{["schema"]="IFM.Backtesting.LegacyControlDatabaseReadSnapshot.v1",["database"]="ifm_backtest_control",["systemIdentifier"]=systemIdentifier,["infrastructureInstance"]=expectedInfrastructureInstance,["transactionIsolation"]="RepeatableReadReadOnly",["sourceSchemaJson"]=sourceSchemaJson,["sourceSchemaSha256"]=sourceSchemaSha256,["allRunRowsRead"]=true,["rowCount"]=count,["currentPointer"]=current,["operations"]=rows,["controlSourceEvents"]=events,["controlCommandJournal"]=commands,["sourceProjectionIntegrityIssues"]=issues,["normalCompatibilityValidated"]=issues.Count==0,["controlStreamCoverageValidated"]=issues.Count==0,["controlStreamSelectorProof"]=selectorProof,["allControlSourceAndCommandRowsRead"]=true,["commandAuditPayloadsDecoded"]=false,["commandIdentifierQualification"]="OriginalRowIdentityAndReservationOnly_NoCommandReplay",["legacyWriterFenceProvenByThisDatabaseRead"]=false,["closureQualifiedByThisDatabaseRead"]=false,["originalRowMutation"]=false,["financialSchemaQueried"]=false};
    }    static async Task<JsonObject> VerifyControlStreamSelectorAsync(NpgsqlConnection connection,NpgsqlTransaction transaction,CancellationToken token)
    {
        const string fixtures="WITH event_stream_id(eventstreamid,eventstream) AS (VALUES (1::bigint,'Command.SystemAdminBacktestingRunCommand.11111111111111111111111111111111'),(2::bigint,'Foreign.Actor.scope'),(3::bigint,'Unrelated.Actor.scope'),(4::bigint,'Command.SystemAdminBacktestingRunCommand.44444444444444444444444444444444')), event_name_id(eventnameid,eventname,eventtypename) AS (VALUES (1,'SystemAdminBacktestingRunAcceptedEvent','Fixture'),(2,'UnsupportedFinalControlEvent','Fixture'),(3,'UnrelatedEvent','Fixture')), event_log(eventstreamid,eventnameid,eventversion,streamversion,commandid,eventpayload) AS (VALUES (1::bigint,1,1::bigint,1::bigint,'11111111-1111-1111-1111-111111111111'::uuid,decode('00','hex')),(1::bigint,2,2::bigint,2::bigint,'11111111-1111-1111-1111-111111111111'::uuid,decode('00','hex')),(2::bigint,1,3::bigint,1::bigint,'11111111-1111-1111-1111-111111111111'::uuid,decode('00','hex')),(3::bigint,3,4::bigint,1::bigint,'11111111-1111-1111-1111-111111111111'::uuid,decode('00','hex')),(4::bigint,2,5::bigint,1::bigint,'11111111-1111-1111-1111-111111111111'::uuid,decode('00','hex')),(99::bigint,1,6::bigint,1::bigint,'11111111-1111-1111-1111-111111111111'::uuid,decode('00','hex')),(1::bigint,999,7::bigint,3::bigint,'11111111-1111-1111-1111-111111111111'::uuid,decode('00','hex')),(99::bigint,999,8::bigint,2::bigint,'11111111-1111-1111-1111-111111111111'::uuid,decode('00','hex'))), ";
        var query=fixtures+ControlStreamEventQuery.Replace("WITH control_streams","control_streams",StringComparison.Ordinal).Replace("public.","",StringComparison.Ordinal);var selected=new HashSet<long>();
        await using(var command=new NpgsqlCommand(query,connection,transaction))await using(var reader=await command.ExecuteReaderAsync(token))while(await reader.ReadAsync(token))selected.Add(reader.GetInt64(0));
        if(!selected.SetEquals([1,2,3,5,6,7,8]))throw new InvalidDataException("LEGACY.EXPORT.CONTROL_STREAM_SELECTOR_FAILED");
        return new JsonObject{["scope"]="ReadOnlySqlValuesFixture_NoSourceRowsWrittenOrInjected",["unknownTailIncluded"]=true,["foreignRecognizedStreamIncludedForRejection"]=true,["unknownOnlyNamespaceStreamIncluded"]=true,["unrelatedStreamExcluded"]=true,["orphanedMetadataIncludedForRejection"]=true};
    }

}
