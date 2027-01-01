namespace TomasAI.IFM.Application.Storage.EventSourceDb;
public sealed partial class EsDailyBoundedOriginalJournalReader
{
 internal const string Sql="""
 WITH source AS MATERIALIZED (SELECT eventstreamid,LEAST(currentversion,$3) AS head FROM event_stream_id WHERE eventstream=$1),
 chosen AS MATERIALIZED (
 SELECT el.eventversion,el.streamversion,n.eventtypename,octet_length(el.eventpayload)::bigint AS bytes
 FROM source s JOIN event_log el ON el.eventstreamid=s.eventstreamid JOIN event_name_id n USING(eventnameid)
 WHERE el.streamversion>$2 AND el.streamversion<=s.head ORDER BY el.streamversion LIMIT ($4+1)),
 bounded AS (SELECT c.*,sum(CASE WHEN eventtypename=ANY($7) THEN bytes ELSE 0 END) OVER(ORDER BY streamversion) AS used FROM chosen c)
 SELECT s.head,b.eventversion,b.streamversion,COALESCE(b.eventtypename=ANY($7),false),
 CASE WHEN b.eventtypename=ANY($7) AND b.bytes<=$5 AND b.used<=$6 AND octet_length(b.eventtypename)<=4096
 THEN (SELECT eventpayload FROM event_log data WHERE data.eventversion=b.eventversion) ELSE NULL END,
 COALESCE(CASE WHEN b.eventtypename=ANY($7) THEN b.bytes ELSE 0 END,0)::bigint,
 COALESCE((b.eventtypename=ANY($7) AND (b.bytes>$5 OR b.used>$6)) OR octet_length(b.eventtypename)>4096,false)
 FROM source s LEFT JOIN bounded b ON true ORDER BY b.streamversion;
 """;
}
