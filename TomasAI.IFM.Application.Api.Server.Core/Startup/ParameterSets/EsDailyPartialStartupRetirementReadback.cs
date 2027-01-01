using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Released-owner metadata and account observation; never requests current-owner recovery coverage.</summary>
public static class EsDailyPartialStartupRetirementReadback
{
 public static async Task<(BrokerSubmissionOwnership Ownership,BrokerAccountSnapshot Account)> ReadAsync(ITradeBroker broker,string account,decimal beforeCash,CancellationToken token)
 {var ownership=await broker.ReadSubmissionOwnershipAsync(token);var actual=await broker.GetAccountSnapshotAsync(token);if(ownership.ExclusiveOwnerActive||ownership.AccountAlias!=account||actual.AccountAlias!=account||actual.Currency!="USD"||!actual.Complete||actual.Positions.Any(p=>p.SignedQuantity!=0)||actual.CashBalance!=beforeCash||actual.Generation!=ownership.BrokerGeneration)throw new InvalidOperationException("PRETRADE.PARTIAL.ACTUAL_RELEASED_FLAT_ACCOUNT_REQUIRED");return(ownership,actual);}
}
