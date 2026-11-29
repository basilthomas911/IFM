using Npgsql;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Api.Server.Benchmarks;

public partial class FuturesItiStorageBaselineBenchmarks
{
    public async Task VerifyDailyAtrWithoutVxAsync()
    {
        qualifying=true;
        foreach(var price in new[]{5020d,4980d})
        {
            var source=SourceCommand(price);
            var input=MessageOrigins.Copy(source,source with {VixFuturesPrice=0});
            var origin=new MessageOrigin(new DateTimeOffset(epoch),"daily-atr-without-vx",Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());
            MessageOrigins.Restore(input,origin);
            var payload=FuturesItiJournalEnvelope.Encode(input);
            input=MessageOrigins.Copy(input,input with {JournalPayload=payload});
            await actor.ProcessPreparedAsync(await actor.PrepareInputsAsync([input]));
            await VerifyEventAsync(input.CommandId,origin.OriginatedAtUtc.UtcDateTime);
            await using(var connection=await database.OpenAsync())
            {
                await using var query=new NpgsqlCommand("SELECT eventversion,eventpayload FROM event_log WHERE commandid=$1",connection);
                query.Parameters.AddWithValue(input.CommandId);await using var rows=await query.ExecuteReaderAsync();
                Require(await rows.ReadAsync(),"Missing Daily event without VX.");
                var saved=EventLogMessagePackCodec.Shared.Deserialize<FuturesItiSignalGeneratedEvent>(rows.GetInt64(0),rows.GetFieldValue<byte[]>(1));
                Require(saved.VixFuturesPrice==0 && saved.FuturesItiSignal!.Threshold==10 && saved.FuturesItiSignal.Lambda==0,
                    "Daily ATR result used a fabricated VX value or changed its threshold.");
            }
            var journal=(await actor.ResidentStore!.ReadOriginalSourceAsync(input.StreamId,input.SourceCursor!.Epoch,input.SourceCursor.Ordinal)).Single();
            var original=FuturesItiJournalEnvelope.Decode(journal.Payload,journal.Id);
            Require(original.VixFuturesPrice==0 && original.InputUnavailableReason is null && original.DailyAtr==input.DailyAtr,"Journal lost the independent Daily ATR inputs.");
            var count=await database.EventCountAsync(input.StreamId);
            await actor.StopAsync();actor=CreateActor();await actor.StartAsync(database.Supervisor);
            var replay=FuturesItiJournalEnvelope.Decode(payload,0);
            await actor.ProcessPreparedAsync(await actor.PrepareInputsAsync([replay]));
            Require(await database.EventCountAsync(input.StreamId)==count,"Restart retry duplicated a Daily signal.");
        }
        Console.WriteLine("Daily ATR without VX PostgreSQL verification passed: both directions, exact ATR threshold, absent VX retained, original timestamps, journal, retry and restart without duplicate signals.");
    }

    public async Task VerifyTimestampPropagationAsync()
    {
        qualifying = true;
        foreach (var age in new[] { 1, 31 })
        {
            var input = SourceCommand(age == 1 ? 5020 : 4980);
            var origin = new MessageOrigin(new DateTimeOffset(epoch.AddSeconds(-age)), "iti-timestamp-test",
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            MessageOrigins.Restore(input, origin);
            var payload = FuturesItiJournalEnvelope.Encode(input);
            input = MessageOrigins.Copy(input, input with { JournalPayload = payload });
            Require(input.OriginatedOn == origin.OriginatedAtUtc.UtcDateTime, "Live command lost its origin.");
            var admission = await actor.PrepareInputsAsync([input]);
            await actor.ProcessPreparedAsync(admission);
            await VerifyEventAsync(input.CommandId, origin.OriginatedAtUtc.UtcDateTime);
            var stored = (await actor.ResidentStore!.ReadOriginalSourceAsync(input.StreamId,input.SourceCursor!.Epoch,input.SourceCursor.Ordinal)).Single();
            Require(MessageOrigins.Get(FuturesItiJournalEnvelope.Decode(stored.Payload,stored.Id)) == origin,
                "PostgreSQL journal changed original timestamp or causation.");
            var count = await database.EventCountAsync(input.StreamId);
            await actor.StopAsync();
            actor = CreateActor();
            await actor.StartAsync(database.Supervisor);
            var replay = FuturesItiJournalEnvelope.Decode(payload, 0);
            Require(MessageOrigins.Get(replay) == origin, "Cold replay changed timestamp or causation.");
            await actor.ProcessPreparedAsync(await actor.PrepareInputsAsync([replay]));
            Require(await database.EventCountAsync(input.StreamId) == count, "Retry duplicated the signal.");
            await VerifyEventAsync(input.CommandId, origin.OriginatedAtUtc.UtcDateTime);
        }
        Console.WriteLine("ITI timestamp PostgreSQL verification passed: fresh and 31-second-old origins, exact CreatedOn, causation, retry and restart without restamping or duplicate signals.");
    }

    async Task VerifyEventAsync(Guid id, DateTime expected)
    {
        await using var connection = await database.OpenAsync();
        await using var query = new NpgsqlCommand("SELECT eventversion,eventpayload FROM event_log WHERE commandid=$1", connection);
        query.Parameters.AddWithValue(id);
        await using var rows = await query.ExecuteReaderAsync();
        Require(await rows.ReadAsync(), "Expected ITI event was not persisted.");
        var saved = EventLogMessagePackCodec.Shared.Deserialize<FuturesItiSignalGeneratedEvent>(rows.GetInt64(0), rows.GetFieldValue<byte[]>(1));
        Require(saved.CreatedOn == expected, "Persisted ITI event changed its original timestamp.");
    }
}
