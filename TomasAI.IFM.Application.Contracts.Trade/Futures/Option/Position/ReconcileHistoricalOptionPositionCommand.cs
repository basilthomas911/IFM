using MessagePack;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Domain.Trade.Shared.Futures.Option.Position;

/// <summary>Offline, version-fenced recovery from retained execution and contract evidence; never submitted as a trading order.</summary>
[MessagePackObject]
public sealed record ReconcileHistoricalOptionPositionCommand : PositionCommand
{
    public const string Verb="ReconcileHistoricalOptionPosition";
    [Key(4)] public long ExpectedStreamVersion {get;init;}
    [Key(5)] public string EvidenceHash {get;init;}=string.Empty;
    [IgnoreMember] public override BoundedContextName RouteTo => Subject.Name == "FuturesVerticalSpreadTradePositionCommand"
        ? BoundedContextName.FuturesVerticalSpreadTradePositionBoundedContext
        : BoundedContextName.FuturesIronCondorTradePositionBoundedContext;
}
