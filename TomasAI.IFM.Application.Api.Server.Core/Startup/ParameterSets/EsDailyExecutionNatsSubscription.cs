using System.Buffers;
using System.Diagnostics;
using NATS.Client.Core;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>
/// Opt-in Core NATS socket callback, with no subscription channel or actor mailbox.
/// Admission runs before payload/header decoding; socket buffers never escape this synchronous callback.
/// </summary>
public sealed class EsDailyExecutionNatsSubscription : NatsSubBase
{
    readonly EsDailyTradeExecutionCommandActor actor;
    readonly CancellationToken lifetime;
    long received, malformed;
    int completed;

    EsDailyExecutionNatsSubscription(INatsConnection connection, EsDailyTradeExecutionCommandActor actor, string lane, CancellationToken token)
        : base(connection, connection.SubscriptionManager, $"Command.{EsDailyTradeExecutionCommandActor.ActorName}.*.{lane}",
            null, new NatsSubOpts(), token)
    { this.actor = actor; lifetime = token; }

    public long Received => Interlocked.Read(ref received);
    public long Malformed => Interlocked.Read(ref malformed);

    public static async Task<EsDailyExecutionNatsSubscription> StartAsync(INatsConnection connection,
        EsDailyTradeExecutionCommandActor actor, string lane, CancellationToken token = default)
    {
        if (!lane.StartsWith("Emulator/", StringComparison.Ordinal) || !lane.EndsWith("/ES/Daily", StringComparison.Ordinal))
            throw new ArgumentException("An exact isolated emulator ES/Daily lane is required.", nameof(lane));
        var subscription = new EsDailyExecutionNatsSubscription(connection, actor, lane, token);
        try
        {
            await connection.AddSubAsync(subscription, token).ConfigureAwait(false);
            await connection.PingAsync(token).ConfigureAwait(false);
            return subscription;
        }
        catch { await subscription.DisposeAsync().ConfigureAwait(false); throw; }
    }

    protected override ValueTask ReceiveInternalAsync(string subject, string? replyTo,
        ReadOnlySequence<byte>? headersBuffer, ReadOnlySequence<byte> payloadBuffer)
    {
        if (Volatile.Read(ref completed) != 0) return ValueTask.CompletedTask;
        Interlocked.Increment(ref received);
        using var message = new SocketMessage(Connection, subject, replyTo, headersBuffer, payloadBuffer);
        try
        {
            var completion = actor.HandleMessageAsync(message, default!, lifetime);
            if (!completion.IsCompleted) throw new InvalidOperationException("Execution ingress must never await from the NATS socket callback.");
            completion.GetAwaiter().GetResult();
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        { Interlocked.Increment(ref malformed); }
        return ValueTask.CompletedTask;
    }

    protected override void TryComplete() => Volatile.Write(ref completed, 1);

    sealed class SocketMessage(INatsConnection connection, string subject, string? replyTo,
        ReadOnlySequence<byte>? headers, ReadOnlySequence<byte> payload) : IActorMessage
    {
        ReadOnlySequence<byte> bytes = payload;
        bool released;
        public ActorSubject Subject => subject.ToSubject();
        public ActorSubject ReplySubject { get; set; } = default!;
        public bool CanReply => !string.IsNullOrEmpty(replyTo);
        public int AdmissionSizeBytes => checked((int)bytes.Length);
        public MessageOrigin? Origin { get; private set; }
        public ActivityContext TraceContext { get; private set; }
        public T? AsCommand<T>() where T : class, ICommand
        {
            ObjectDisposedException.ThrowIf(released, this);
            var message = NatsMsg<T>.Build(subject, replyTo, in headers, in bytes, connection, connection.HeaderParser,
                NatsMessagePackSerializer<T>.Default);
            Origin = MessageOriginHeaders.Read(message.Headers);
            TraceContext = NatsActorTrace.Extract(message.Headers);
            return message.Data is null ? null : MessageOrigins.Restore(message.Data, Origin);
        }
        public T? AsEvent<T>() where T : class, IEvent => throw new NotSupportedException("Execution ingress accepts submissions only.");
        public T? AsQuery<T, TResult>() where T : class, IQuery<TResult> where TResult : class => throw new NotSupportedException();
        public ValueTask ReplyAsync<T>(T result) where T : class => throw new NotSupportedException("No request/reply success is synthesized.");
        public void ReleasePayload() { released = true; bytes = default; }
        public void Dispose() => ReleasePayload();
    }
}
