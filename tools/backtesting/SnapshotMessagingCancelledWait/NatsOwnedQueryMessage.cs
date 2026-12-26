using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using NATS.Client.Core;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

/// <summary>
/// Query message that owns a NATS pooled payload until the query is deserialized.
/// Reply metadata remains valid after the serialized request payload is released.
/// </summary>
public sealed class NatsOwnedQueryMessage : IActorMessage
{
    readonly INatsConnection _connection;
    readonly TimeProvider _clock;
    readonly string? _replyTo;
    NatsMemoryOwner<byte> _owner;
    int _released;

    public NatsOwnedQueryMessage(
        NatsMsg<NatsMemoryOwner<byte>> sourceMessage,
        ActorSubject subject, TimeProvider? timeProvider = null)
    {
        Origin = global::TomasAI.IFM.Framework.Messaging.Nats.MessageOriginHeaders.Read(sourceMessage.Headers);
        _connection = sourceMessage.Connection;
        _clock = timeProvider ?? TimeProvider.System;
        _replyTo = sourceMessage.ReplyTo;
        _owner = sourceMessage.Data;
        Subject = subject;
        TraceContext = global::TomasAI.IFM.Framework.Messaging.Nats.NatsActorTrace.Extract(sourceMessage.Headers);
        NatsMessagingMetrics.AcquirePayloadLease(_owner.Memory.Length);
    }

    public MessageOrigin? Origin { get; }

    public System.Diagnostics.ActivityContext TraceContext { get; }

    public ActorSubject Subject { get; }

    public int AdmissionSizeBytes
        => Volatile.Read(ref _released) == 0 ? _owner.Memory.Length : 0;

    public bool CanReply => !string.IsNullOrEmpty(_replyTo);

    public ActorSubject ReplySubject { get; set; } = default!;

    internal bool IsPayloadReleased => Volatile.Read(ref _released) != 0;

    public TCommand? AsCommand<TCommand>() where TCommand : class, ICommand
        => throw new InvalidOperationException(
            "An owned query message cannot be deserialized as a command.");

    public TEvent? AsEvent<TEvent>() where TEvent : class, IEvent
        => throw new InvalidOperationException(
            "An owned query message cannot be deserialized as an event.");

    public TQuery? AsQuery<TQuery, TResult>()
        where TQuery : class, IQuery<TResult>
        where TResult : class
        => Deserialize<TQuery>();

    T? Deserialize<T>() where T : class
    {
        ObjectDisposedException.ThrowIf(
            Volatile.Read(ref _released) != 0,
            nameof(NatsOwnedQueryMessage));
        var owner = _owner;
        if (owner.Memory.IsEmpty)
            return default;
        var value = NatsMessagePackSerializer<T>.Default.Deserialize(
            new System.Buffers.ReadOnlySequence<byte>(owner.Memory));
        return value is null ? null : MessageOrigins.Restore(value, Origin);
    }

    public async ValueTask ReplyAsync<TResult>(TResult result) where TResult : class
    {
        if (string.IsNullOrEmpty(_replyTo))
            return;
        await NatsWireResourceAccess.SubjectAsync(_connection!,"publish",_replyTo,__wireSubject=>_connection.PublishAsync(__wireSubject,
            result,
            headers: global::TomasAI.IFM.Framework.Messaging.Nats.MessageOriginHeaders.Add(null,
                MessageOrigins.ForPublication(result, _clock)),
            serializer: NatsMessagePackSerializer<TResult>.Default)).ConfigureAwait(false);
    }

    public void ReleasePayload()
    {
        if (Interlocked.Exchange(ref _released, 1) != 0)
            return;
        _owner.Dispose();
        _owner = default;
        NatsMessagingMetrics.ReleasePayloadLease();
    }

    public void Dispose() => ReleasePayload();

    public NatsMsg<byte[]> GetMessage()
        => throw new InvalidOperationException(
            "Owned query payloads cannot be exposed as byte arrays.");
}
