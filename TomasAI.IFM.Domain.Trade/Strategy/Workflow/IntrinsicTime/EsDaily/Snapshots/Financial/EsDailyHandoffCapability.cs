namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
/// <summary>Resolved controller capability, distinct from the persisted EffectPolicy manifest.
/// The isolated controller must validate that manifest before constructing bindings.</summary>
public sealed record EsDailyHandoffCapability(string ProfileId,bool AllowStrategyAudit,bool AllowFinancialCommit);
