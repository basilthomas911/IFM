using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using NATS.Client.Core;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

/// <summary>
/// Represents a message used in the NATS-based actor messaging system, encapsulating the underlying NATS message and
/// providing methods to deserialize its data into specific command, event, or query types.
/// </summary>
/// <remarks>This type is designed to facilitate communication between actors in a distributed system using NATS
/// as the messaging infrastructure. It provides utility methods to deserialize the message payload into strongly-typed
/// data structures, as well as a mechanism to send replies.</remarks>
/// <param name="NatsMessage"></param>
public sealed class NatsActorMessage : IActorMessage
{
    static readonly NatsMessagePackDataSerializer _dataSerializer = new();

    public NatsActorMessage(NatsMsg<byte[]> natsMessage, TimeProvider? timeProvider = null)
    {
        NatsMessage = natsMessage;
        _clock = timeProvider ?? TimeProvider.System;
        Origin = global::TomasAI.IFM.Framework.Messaging.Nats.MessageOriginHeaders.Read(natsMessage.Headers);
        TraceContext = global::TomasAI.IFM.Framework.Messaging.Nats.NatsActorTrace.Extract(natsMessage.Headers);
    }

    public NatsMsg<byte[]> NatsMessage { get; }

    public MessageOrigin? Origin { get; }

    readonly TimeProvider _clock;

    public System.Diagnostics.ActivityContext TraceContext { get; }

    readonly ActorSubject? _subject;

    internal NatsActorMessage(NatsMsg<byte[]> natsMessage, ActorSubject subject)
        : this(natsMessage)
    {
        _subject = subject;
        NatsMessagingMetrics.RecordLegacyPayloadCopy(natsMessage.Data?.Length ?? 0);
    }

    public int AdmissionSizeBytes => NatsMessage.Data?.Length ?? 0;

    public bool CanReply => !string.IsNullOrEmpty(NatsMessage.ReplyTo);

    public TCommand? AsCommand<TCommand>() where TCommand : class, ICommand
       => RestoreOrigin(_dataSerializer.Deserialize<TCommand>(NatsMessage.Data!));

    public TEvent? AsEvent<TEvent>() where TEvent : class, IEvent
        => RestoreOrigin(_dataSerializer.Deserialize<TEvent>(NatsMessage.Data!));

    public TQuery? AsQuery<TQuery, TResult>()
        where TQuery : class, IQuery<TResult>
        where TResult : class
        => RestoreOrigin(_dataSerializer.Deserialize<TQuery>(NatsMessage.Data!));

    T? RestoreOrigin<T>(T? value) where T : class
        => value is null ? null : MessageOrigins.Restore(value, Origin);

    public async ValueTask ReplyAsync<TResult>(TResult result) where TResult : class
    {
        if (!string.IsNullOrEmpty(NatsMessage.ReplyTo))
        {
            await NatsWireResourceAccess.MessageAsync(NatsMessage!,"reply",()=>NatsMessage.ReplyAsync(
                result,
                headers: global::TomasAI.IFM.Framework.Messaging.Nats.MessageOriginHeaders.Add(null,
                    MessageOrigins.ForPublication(result, _clock)),
                serializer: NatsMessagePackSerializer<TResult>.Default)).ConfigureAwait(false);
        }
    }

    public ActorSubject Subject
        => _subject ?? ToSubject(NatsMessage.Subject);

    public ActorSubject SourceSubject => ToSubject(NatsMessage.Subject);

    public ActorSubject ReplySubject { get; set; } = default!;

    public NatsMsg<byte[]> GetMessage()
        => NatsMessage!;

    public void ReleasePayload()
    {
        // Legacy byte[] messages are GC-owned and have no explicit payload lease.
    }

    public void Dispose()
    {
        // No unmanaged or pooled ownership on the staged legacy path.
    }

    static ActorSubject ToSubject(string subject)
        => subject.ToSubject();


}
