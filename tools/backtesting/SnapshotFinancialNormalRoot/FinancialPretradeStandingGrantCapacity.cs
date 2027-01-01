using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Shares the qualification contract's exact unused-standing-grant hold comparison.</summary>
public static class FinancialPretradeStandingGrantCapacity
{ public static bool Matches(EsDailyExecutionGrant grant,FinancialCapacityUsage actual)=>FinancialUnusedGrantCapacity.Matches(grant,actual); }
