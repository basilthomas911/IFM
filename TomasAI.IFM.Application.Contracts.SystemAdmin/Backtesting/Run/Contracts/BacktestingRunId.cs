using MessagePack;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

[MessagePackObject]
public readonly record struct BacktestingRunId([property: Key(0)] Guid Value) : IActorEntityId
{
    [IgnoreMember] public bool IsValid => Value != Guid.Empty;
    public string Format() => Value.ToString("N");
}
