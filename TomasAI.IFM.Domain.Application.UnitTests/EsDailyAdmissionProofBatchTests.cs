using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyAdmissionProofBatchTests
{
    internal sealed class Clock(DateTimeOffset now) : TimeProvider { public DateTimeOffset Now = now; public override DateTimeOffset GetUtcNow() => Now; }
    internal sealed class Fixture
    {
        internal readonly IEventSourceActorDbContext Sessions = Substitute.For<IEventSourceActorDbContext>();
        internal readonly IEventSourceActorDbContext Source = Substitute.For<IEventSourceActorDbContext>();
        internal readonly EventLogOwnershipReadModel[] OriginalRows;
        internal IReadOnlyList<EventLogOwnershipReadModel> Rows;
        internal CommandLogReadModel? Audit;
        internal readonly ObserveEsDailyFramesCommand Command;
        internal readonly Clock Time;
        internal int Batches, Audits;
        internal Fixture()
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "genuine-es-20261104-indicator-receipts-v1.json")));
            var data = document.RootElement;
            OriginalRows = data.GetProperty("Events").EnumerateArray().Select(row =>
            {
                var bytes = Convert.FromBase64String(row.GetProperty("EventPayloadBase64").GetString()!);
                Assert.Equal(row.GetProperty("EventPayloadSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(bytes)));
                var source = new EventLogReadModel(row.GetProperty("EventStreamId").GetInt64(), row.GetProperty("EventName").GetString()!,
                    row.GetProperty("EventTypeName").GetString()!, row.GetProperty("EventVersion").GetInt64(), bytes,
                    row.GetProperty("CommandId").GetGuid(), row.GetProperty("EventTimestamp").GetString()!, row.GetProperty("StreamVersion").GetInt64(),
                    Origin(row.GetProperty("MessageOriginJson")));
                return new EventLogOwnershipReadModel(source, source.EventStreamId, row.GetProperty("EventStream").GetString());
            }).ToArray();
            var emaRow = Assert.Single(OriginalRows, row => row.Event.ToDomainEvent() is FuturesEmaSignalGeneratedEvent);
            var atrRow = Assert.Single(OriginalRows, row => row.Event.ToDomainEvent() is FuturesAtrSignalGeneratedEvent);
            Rows = [emaRow, atrRow];
            var ema = (FuturesEmaSignalGeneratedEvent)emaRow.Event.ToDomainEvent()!;
            var atr = (FuturesAtrSignalGeneratedEvent)atrRow.Event.ToDomainEvent()!;
            var published = Math.Max(Ns(ema.FuturesEmaSignal.Metadata.CalculatedAtUtc), Ns(atr.FuturesAtrSignal.Metadata.CalculatedAtUtc));
            var epoch = Guid.NewGuid();
            var id = new EsDailySessionEntityId(Guid.NewGuid(), new(2026, 11, 4), "ES20261218", "RawWithInitialBarCalibration.v1");
            Command = new() { EntityId = id, CommandId = Guid.NewGuid(), SourceEpoch = epoch,
                Subject = new(ActorType.Command, ObserveEsDailyFramesCommand.Actor, ObserveEsDailyFramesCommand.Verb, id.Format()),
                NativeCursor = new("GLBX.MDP3", 1, 10252, epoch, 1, 1, [Guid.NewGuid()]),
                Frames = [new(1, published + 100, ema.FuturesEmaSignal.Price, 1, new() { EmaEventId = ema.Id, EmaEventLogId = emaRow.Event.EventVersion,
                    AtrEventId = atr.Id, AtrEventLogId = atrRow.Event.EventVersion, BarEndNs = Ns(ema.Observation.IntervalEndUtc), PublishedNs = published,
                    Ema20 = (double)ema.FuturesEmaSignal.Ema20!, Ema50 = (double)ema.FuturesEmaSignal.Ema50!, Ema200 = (double)ema.FuturesEmaSignal.Ema200!, Atr14 = atr.FuturesAtrSignal.AtrValue })] };
            Time = new(DateTimeOffset.UnixEpoch.AddTicks((published + 100) / 100));
            var snapshot = new EsDailySessionStateSnapshottedEvent { Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), EntityId = id,
                Subject = new(ActorType.Event, EsDailySessionStateSnapshottedEvent.Actor, EsDailySessionStateSnapshottedEvent.Verb, id.Format()),
                Definition = new() { Id = id, Revision = 1,
                Activation = new() { SourceEpoch = epoch }, Operations = [new(Guid.NewGuid(), "fixture operation")] } };
            var checkpoint = new EventStreamReadModel { EventVersion = 1, StreamVersion = 1, EventTypeName = snapshot.GetType().AssemblyQualifiedName!, EventData = EventLogMessagePackCodec.Shared.Serialize(snapshot) };
            Sessions.GetEventStreamIdFromDbAsync(id.CommandStream).Returns(new EventStreamIdReadModel(17, id.CommandStream));
            Sessions.MapReduceActorEventStreamFromCreationWithCheckpointAsync<EsDailySessionCommandState, EsDailySessionStateSnapshottedEvent>(id.CommandStream,
                Arg.Any<Action<IEnumerable<EventStreamReadModel>>>(), Arg.Any<CancellationToken>()).Returns(call =>
                { call.ArgAt<Action<IEnumerable<EventStreamReadModel>>>(1)([checkpoint]); return ValueTask.CompletedTask; });
            var audited = data.GetProperty("Audit");
            Audit = new(audited.GetProperty("CommandId").GetGuid(), audited.GetProperty("StreamId").GetString()!,
                Enum.Parse<BoundedContextName>(audited.GetProperty("ActorName").GetString()!), audited.GetProperty("CommandName").GetString()!,
                DateTime.Parse(audited.GetProperty("CommandTimestamp").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                audited.GetProperty("CommandData").GetString()!, Convert.FromBase64String(audited.GetProperty("PayloadBase64").GetString()!),
                audited.GetProperty("Format").GetInt16(), audited.GetProperty("Version").GetInt32(), Convert.FromHexString(audited.GetProperty("Sha256").GetString()!), Origin(audited.GetProperty("MessageOriginJson")));
            Source.ReadEventLogOwnershipPairAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(_ => { Batches++; return Task.FromResult(Rows); });
            Source.GetCommandLogAsync(Arg.Any<Guid>()).Returns(_ => { Audits++; return Task.FromResult(Audit); });
        }
        internal EsDailySessionAdmission Admission(IEventSourceActorDbContext? source = null) => new(Substitute.For<IParameterSetsApi>(), Substitute.For<IMarketDataQueryApi>(),
            source ?? Source, Substitute.For<IMarketSessionCalendar>(), Time, new(Sessions));
        internal Task<string?> RejectAsync(ObserveEsDailyFramesCommand? command = null) => Admission().SourceRejectionAsync(command ?? Command, default).AsTask();
        internal void ChangeAtr(Func<FuturesAtrSignalGeneratedEvent, FuturesAtrSignalGeneratedEvent> change)
        {
            Rows = Rows.Select(row => row.Event.ToDomainEvent() is FuturesAtrSignalGeneratedEvent atr
                ? row with { Event = row.Event with { EventData = EventLogMessagePackCodec.Shared.Serialize(change(atr)) } } : row).ToArray();
        }
        static MessageOrigin? Origin(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : MessageOriginJson.Deserialize(value.GetString());
        static long Ns(DateTimeOffset at) => (at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
    }

    [Fact]
    public async Task Actual_original_codec_rows_use_one_fresh_pair_and_the_same_audit_without_owner_lookup_fallback()
    {
        var fixture = new Fixture(); Assert.Null(await fixture.RejectAsync()); Assert.Null(await fixture.RejectAsync());
        Assert.Equal(2, fixture.Batches); Assert.Equal(2, fixture.Audits); // No proof cache.
        Assert.DoesNotContain(fixture.Source.ReceivedCalls(), call => call.GetMethodInfo().Name is nameof(IEventSourceActorDbContext.GetEventLogByEventIdAsync) or nameof(IEventSourceActorDbContext.GetEventStreamIdFromDbAsync));
    }

    [Theory]
    [InlineData("missing-ema")] [InlineData("missing-atr")] [InlineData("foreign-row")] [InlineData("wrong-type")] [InlineData("wrong-value")] [InlineData("duplicate-ids")]
    public async Task Missing_foreign_or_changed_originals_keep_source_mismatch(string mutation)
    {
        var fixture = new Fixture(); var evidence = fixture.Command.Frames[0].Indicators;
        if (mutation == "missing-ema") fixture.Rows = fixture.Rows.Where(row => row.Event.EventVersion != evidence.EmaEventLogId).ToArray();
        if (mutation == "missing-atr") fixture.Rows = fixture.Rows.Where(row => row.Event.EventVersion != evidence.AtrEventLogId).ToArray();
        if (mutation == "foreign-row") fixture.Rows = fixture.Rows.Append(fixture.Rows[0] with { Event = fixture.Rows[0].Event with { EventVersion = long.MaxValue } }).ToArray();
        if (mutation == "wrong-type") fixture.Rows = fixture.Rows.Select(row => row.Event.EventVersion == evidence.AtrEventLogId ? row with { Event = row.Event with { EventData = fixture.Rows[0].Event.EventData, EventTypeName = fixture.Rows[0].Event.EventTypeName } } : row).ToArray();
        if (mutation == "wrong-value") fixture.ChangeAtr(atr => atr with { FuturesAtrSignal = atr.FuturesAtrSignal with { AtrValue = atr.FuturesAtrSignal.AtrValue + 1 } });
        if (mutation == "duplicate-ids") fixture.Rows = fixture.Rows.Where(row => row.Event.EventVersion == evidence.EmaEventLogId).ToArray();
        var command = mutation == "duplicate-ids" ? fixture.Command with { Frames = [fixture.Command.Frames[0] with { Indicators = evidence with { AtrEventLogId = evidence.EmaEventLogId } }] } : fixture.Command;
        Assert.Equal("ES_DAILY.INDICATOR_SOURCE_MISMATCH", await fixture.RejectAsync(command));
    }

    [Theory]
    [InlineData("ema-id")] [InlineData("atr-id")] [InlineData("bar-end")] [InlineData("published")] [InlineData("ema-value")] [InlineData("atr-value")] [InlineData("provisional")] [InlineData("foreign-contract")]
    public async Task Every_current_indicator_claim_is_reauthenticated_before_lineage_or_owner(string mutation)
    {
        var fixture = new Fixture(); var frame = fixture.Command.Frames[0]; var evidence = frame.Indicators;
        evidence = mutation switch
        {
            "ema-id" => evidence with { EmaEventId = Guid.NewGuid() }, "atr-id" => evidence with { AtrEventId = Guid.NewGuid() },
            "bar-end" => evidence with { BarEndNs = evidence.BarEndNs + 100 }, "published" => evidence with { PublishedNs = evidence.PublishedNs - 100 },
            "ema-value" => evidence with { Ema20 = evidence.Ema20 + .25 }, "atr-value" => evidence with { Atr14 = evidence.Atr14 + 1 }, _ => evidence
        };
        if (mutation == "provisional") fixture.Rows = fixture.Rows.Select(row => row.Event.ToDomainEvent() is FuturesEmaSignalGeneratedEvent ema
            ? row with { Event = row.Event with { EventData = EventLogMessagePackCodec.Shared.Serialize(ema with { FuturesEmaSignal = ema.FuturesEmaSignal with { IsProvisional = true } }) } } : row).ToArray();
        if (mutation == "foreign-contract") fixture.ChangeAtr(atr => atr with { FuturesAtrSignal = atr.FuturesAtrSignal with { ContractId = "NQ20261218" } });
        Assert.Equal("ES_DAILY.INDICATOR_SOURCE_MISMATCH", await fixture.RejectAsync(fixture.Command with { Frames = [frame with { Indicators = evidence }] }));
        Assert.Equal(0, fixture.Audits);
    }

    [Theory]
    [InlineData("unknown-owner")] [InlineData("foreign-name")] [InlineData("foreign-id")]
    public async Task Actor_authentication_still_rejects_wrong_actual_owner(string mutation)
    {
        var fixture = new Fixture(); fixture.Rows = fixture.Rows.Select((row, index) => index != 0 ? row : mutation switch
        { "unknown-owner" => row with { OwnerStreamId = null, OwnerStream = null }, "foreign-name" => row with { OwnerStream = "Command.Foreign.Generate.X" }, _ => row with { OwnerStreamId = long.MaxValue } }).ToArray();
        Assert.Equal("ES_DAILY.INDICATOR_SOURCE_OWNER_MISMATCH", await fixture.RejectAsync());
        Assert.Equal(1, fixture.Audits);
    }

    [Fact]
    public async Task Missing_or_corrupt_audit_precedes_unknown_owner_and_is_never_cached()
    {
        var fixture = new Fixture(); Assert.Null(await fixture.RejectAsync());
        fixture.Rows = fixture.Rows.Select(row => row with { OwnerStream = null, OwnerStreamId = null }).ToArray();
        var original = fixture.Audit!; fixture.Audit = original with { CommandPayloadSha256 = new byte[32] };
        Assert.Equal("ES_DAILY.INDICATOR_SOURCE_LINEAGE_UNPROVEN", await fixture.RejectAsync());
        fixture.Audit = null;
        Assert.Equal("ES_DAILY.INDICATOR_SOURCE_LINEAGE_UNPROVEN", await fixture.RejectAsync());
        Assert.Equal(3, fixture.Batches); Assert.Equal(3, fixture.Audits);
    }

    [Theory]
    [InlineData(true, 0L)] [InlineData(true, -1L)] [InlineData(false, 0L)] [InlineData(false, -1L)]
    public async Task Owning_admission_rejects_nonpositive_source_id_before_any_database_read(bool ema, long id)
    {
        var fixture = new Fixture(); fixture.Source.ClearReceivedCalls(); var frame = fixture.Command.Frames[0];
        var evidence = ema ? frame.Indicators with { EmaEventLogId = id } : frame.Indicators with { AtrEventLogId = id };
        Assert.Equal("ES_DAILY.INDICATOR_RECEIPTS_REQUIRED", await fixture.RejectAsync(fixture.Command with { Frames = [frame with { Indicators = evidence }] }));
        Assert.Equal(0, fixture.Batches); Assert.Equal(0, fixture.Audits);
        Assert.Empty(fixture.Source.ReceivedCalls());
    }

    [Fact]
    public async Task Future_frame_and_wrong_session_still_reject_before_receipt_reads()
    {
        var fixture = new Fixture(); var frame = fixture.Command.Frames[0];
        Assert.Equal("ES_DAILY.INDICATOR_RECEIPTS_REQUIRED", await fixture.RejectAsync(fixture.Command with { Frames = [frame with { EventNs = frame.EventNs + 100 }] }));
        Assert.Equal("ES_DAILY.SOURCE_SESSION_MISMATCH", await fixture.RejectAsync(fixture.Command with { SourceEpoch = Guid.NewGuid() }));
        Assert.Equal(0, fixture.Batches);
    }

    [Fact]
    public async Task Corrupt_original_binary_cannot_become_a_qualified_or_cached_receipt()
    {
        var fixture = new Fixture(); fixture.Rows = fixture.Rows.Select((row, index) => index != 0 ? row : row with { Event = row.Event with { EventData = [1, 2, 3] } }).ToArray();
        var originalDecodeError = Record.Exception(() => fixture.Rows[0].Event.ToDomainEvent());
        var error = await Record.ExceptionAsync(() => fixture.RejectAsync());
        if (originalDecodeError is not null) Assert.IsType(originalDecodeError.GetType(), error);
        else { Assert.Null(error); Assert.Equal("ES_DAILY.INDICATOR_SOURCE_MISMATCH", await fixture.RejectAsync()); }
        Assert.Equal(0, fixture.Audits);
    }
}
