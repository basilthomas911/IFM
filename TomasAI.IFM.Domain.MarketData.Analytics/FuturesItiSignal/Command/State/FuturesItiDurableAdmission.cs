using MessagePack;
using NATS.Client.Core;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;

[GeneratedMessagePackResolver]
internal partial class FuturesItiJournalResolver;

/// <summary>Explicit replay metadata beside the unchanged six-key original
/// journal envelope. Ordinary Development entries retain their original bytes.</summary>
[MessagePackObject]
public sealed record FuturesItiReplayJournalEnvelope(
    [property: Key(0)] FuturesItiJournalEnvelope Source,
    [property: Key(1)] string OriginWire);

/// <summary>Unserializable capability issued only after the exact batch has been journaled by its fenced owner.</summary>
public sealed class FuturesItiDurableAdmission
{
    internal FuturesItiDurableAdmission(FuturesItiResidentCoordinator store, GenerateFuturesItiSignalCommand[] inputs)
        => (Store, Inputs) = (store, inputs);
    internal FuturesItiResidentCoordinator Store { get; }
    internal GenerateFuturesItiSignalCommand[] Inputs { get; }
    internal bool Matches(GenerateFuturesItiSignalCommand command)
        => ReferenceEquals(command.ResidentAdmission, this) && ReferenceEquals(command.ResidentBatch, Inputs);
}

/// <summary>Binary journal envelope preserves original message origins independently from command serialization.</summary>
[MessagePackObject]
public sealed record FuturesItiJournalEnvelope(
    [property: Key(0)] GenerateFuturesItiSignalCommand Command,
    [property: Key(1)] long OriginUtcTicks,
    [property: Key(2)] string? ClockDomain,
    [property: Key(3)] Guid? RunId,
    [property: Key(4)] Guid? Generation,
    [property: Key(5)] Guid? Causation)
{
    public static byte[] Encode(GenerateFuturesItiSignalCommand command)
    {
        var origin = MessageOrigins.Get(command);
        var source = new FuturesItiJournalEnvelope(command, origin?.OriginatedAtUtc.UtcTicks ?? 0,
            origin?.ClockDomainId, origin?.RunId, origin?.Generation, origin?.CausationId);
        return origin?.ReplayFrameId is not null
            ? MessagePackSerializer.Serialize(new FuturesItiReplayJournalEnvelope(source, MessageOriginBinary.Serialize(origin)))
            : MessagePackSerializer.Serialize(source);
    }
    public static GenerateFuturesItiSignalCommand Decode(byte[] payload, long sequence)
    {
        return DecodeCore(payload, sequence, null);
    }
    /// <summary>Creation boundary for an explicitly capture-owned replay WAL.
    /// Supplies provenance only when the newly decoded source has none; it never
    /// restamps an already associated message or upgrades a known legacy origin.</summary>
    public static GenerateFuturesItiSignalCommand DecodeCapturedReplayInput(byte[] payload, long sequence, MessageOrigin capture)
    {
        if (capture.ReplayFrameId is null || capture.ReplayMessageId is null) throw new ArgumentException("A complete captured replay origin is required.", nameof(capture));
        return DecodeCore(payload, sequence, capture);
    }
    static GenerateFuturesItiSignalCommand DecodeCore(byte[] payload, long sequence, MessageOrigin? capture)
    {
        var reader = new MessagePackReader(new System.Buffers.ReadOnlySequence<byte>(payload));
        var replay = reader.ReadArrayHeader() == 2;
        FuturesItiJournalEnvelope input; MessageOrigin? origin;
        if (replay)
        {
            var envelope = MessagePackSerializer.Deserialize<FuturesItiReplayJournalEnvelope>(payload);
            input = envelope.Source; origin = MessageOriginBinary.Deserialize(envelope.OriginWire);
            if (origin.ReplayFrameId is null || origin.ReplayMessageId is null || input.OriginUtcTicks != origin.OriginatedAtUtc.UtcTicks
                || input.ClockDomain != origin.ClockDomainId || input.RunId != origin.RunId || input.Generation != origin.Generation
                || input.Causation != origin.CausationId)
                throw new InvalidDataException("ITI.REPLAY_JOURNAL_ORIGIN_CONFLICT");
        }
        else
        {
            input = MessagePackSerializer.Deserialize<FuturesItiJournalEnvelope>(payload);
            origin = input.OriginUtcTicks == 0 ? null : new MessageOrigin(new DateTimeOffset(input.OriginUtcTicks, TimeSpan.Zero),
                input.ClockDomain!, input.RunId, input.Generation, input.Causation);
        }
        if (capture is not null)
        {
            if (origin is null)
                origin = new(capture.OriginatedAtUtc, capture.ClockDomainId, capture.RunId, capture.Generation,
                    capture.ReplayMessageId, capture.ReplayFrameId, input.Command.CommandId);
            else if (origin.RunId != capture.RunId || origin.Generation != capture.Generation || origin.ReplayFrameId != capture.ReplayFrameId
                || origin.ClockDomainId != capture.ClockDomainId || origin.OriginatedAtUtc != capture.OriginatedAtUtc)
                throw new InvalidDataException("ITI.REPLAY_CAPTURE_ORIGIN_CONFLICT");
        }
        // Recovery keeps the identical raw bytes/source fingerprint. Delivery permission is ephemeral,
        // and only an explicitly validated current case capture can authorize a case-origin evaluation.
        var delivery=capture is { RunId:not null,Generation:not null,ReplayFrameId:not null,ReplayMessageId:not null }&&capture.RunId!=Guid.Empty&&capture.Generation!=Guid.Empty&&capture.ReplayFrameId!=Guid.Empty&&capture.ReplayMessageId!=Guid.Empty
            ?FuturesItiDeliveryOrigin.CaseFeedIntake:FuturesItiDeliveryOrigin.OperationalRecovery;
        return MessageOrigins.Restore(input.Command with { JournalSequence = sequence, JournalPayload = payload,StrategyDelivery=delivery }, origin);
    }
}

/// <summary>Materialized local dispatch; neither raw ticks nor acknowledgements make a NATS round trip.</summary>
internal sealed class FuturesItiLocalMessage(GenerateFuturesItiSignalCommand command) : IActorMessage
{
    public ServiceResult? Result { get; private set; }
    public ActorSubject Subject => command.Subject;
    public ActorSubject ReplySubject { get; set; } = default!;
    public TCommand? AsCommand<TCommand>() where TCommand : class, ICommand => command as TCommand;
    public TEvent? AsEvent<TEvent>() where TEvent : class, IEvent => default;
    public TQuery? AsQuery<TQuery, TResult>() where TQuery : class, IQuery<TResult> where TResult : class => default;
    public ValueTask ReplyAsync<TResult>(TResult result) where TResult : class { Result = result as ServiceResult; return ValueTask.CompletedTask; }
    public void ReleasePayload() { }
    public NatsMsg<byte[]> GetMessage() => default;
    public void Dispose() { }
}

public interface IFuturesItiResidentRepository : IResidentCommandStateRepository<FuturesItiSignalCommandState>
{
    FuturesItiResidentCoordinator? ResidentStore { get; }
    ValueTask OpenResidentWriterAsync(ICommandActorContext context, CancellationToken token);
    ValueTask CloseResidentWriterAsync();
    void AdvanceProcessed(string stream, long sequence);
}
