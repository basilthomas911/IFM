namespace TomasAI.IFM.Shared.EventModelActor.Contracts;

/// <summary>Optional host-owned processing context. Enter synchronously on the
/// handler's execution context and keep the scope until the real handler finishes,
/// including detached cancellation cleanup. Ordinary hosts need no implementation.</summary>
public interface IActorMessageOriginScope
{
    IDisposable? Enter(IActorMessage message);
    IDisposable? EnterBatch(IReadOnlyList<IActorMessage> messages);
}
