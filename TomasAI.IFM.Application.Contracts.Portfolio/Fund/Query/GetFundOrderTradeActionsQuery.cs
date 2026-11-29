using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.Common;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Queries;

/// <summary>Reads backend-owned actions for one selected Portfolio/Fund/order/trade.</summary>
[MessagePackObject(AllowPrivate = true)]
public sealed record GetFundOrderTradeActionsQuery : IQuery<FundOrderTradeActionsReadModel>
{
    public const string Actor = PortfolioQueryRoutes.Fund;
    public const string Verb = "GetFundOrderTradeActions";
    public const int ErrorId = 34100;
    [Key(0)] public ActorSubject Subject { get; init; }
    [Key(1)] public ActorEntityId EntityId { get; init; } = ActorEntityId.Default;
    [Key(2)] public int PortfolioId { get; init; }
    [Key(3)] public int FundId { get; init; }
    [Key(4)] public int OrderId { get; init; }
    [Key(5)] public int TradeId { get; init; }
    [Key(6)] public Guid CorrelationId { get; init; }
    [Key(7)] public DateTime RequestedOnUtc { get; init; }
    [Key(8)] public PortfolioAccessContext Access { get; init; } = new();
    [IgnoreMember] public int ErrorCode => ErrorId;
    [IgnoreMember] public string? QueryParams => EntityId.Format();
    [IgnoreMember] IActorEntityId IQuery.EntityId => EntityId;
}
