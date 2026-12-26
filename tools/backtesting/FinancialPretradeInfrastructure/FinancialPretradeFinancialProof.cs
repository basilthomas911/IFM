using System.Text.Json;
using System.Security.Cryptography;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseControl;
namespace Ifm.FinancialPretradeInfrastructure;
public sealed record PretradeFinancialInspection(FinancialOwnedSubject Subject,long OriginalClockNs,Guid GrantId,long FinancialRevision,int Orders,int Fills,int OpenPositions,int PendingOrders,long UnconfirmedWrites,int UnsettledCallbacks,bool AccountComplete,bool TrialBalanceBalanced,decimal Cash,JsonElement Evidence);
public static class PretradeFinancialProof
{
 public static void Require(PretradeFinancialInspection x,ControlAttemptAddress at,string account,decimal startingCash)
 {
  if(x.Subject.RunId!=at.RunId||x.Subject.ControlGeneration!=at.Generation||x.Subject.AccountId!=account||x.OriginalClockNs<=0||x.GrantId==Guid.Empty||x.FinancialRevision<=0||x.Orders!=0||x.Fills!=0||x.OpenPositions!=0||x.PendingOrders!=0||x.UnconfirmedWrites!=0||x.UnsettledCallbacks!=0||!x.AccountComplete||!x.TrialBalanceBalanced||x.Cash!=startingCash)throw new InvalidDataException("PRETRADE.PRESERVE.GENUINE_BASELINE_REQUIRED");
  var l=x.Evidence.GetProperty("Ledger");var t=x.Evidence.GetProperty("TrialBalance");var g=x.Evidence.GetProperty("OriginalCommittedGrant");
  var own=x.Evidence.GetProperty("Ownership");var capacity=l.GetProperty("Value").GetProperty("Capacity");var callbacks=x.Evidence.GetProperty("Callbacks");
  if(!x.Evidence.GetProperty("ActualGrantRetired").GetBoolean()||x.Evidence.GetProperty("BeforeFinancialRevision").GetInt64()<1||x.Evidence.GetProperty("BeforeFinancialRevision").GetInt64()>=x.FinancialRevision||own.GetProperty("ExclusiveOwnerActive").GetBoolean()||capacity.GetProperty("ReservedFundLossCapital").GetDecimal()!=0||capacity.GetProperty("Scopes").EnumerateArray().Any(v=>v.GetProperty("Held").GetDecimal()!=0||v.GetProperty("Working").GetDecimal()!=0||v.GetProperty("Position").GetDecimal()!=0)||callbacks.GetProperty("UnsettledOrders").GetInt32()!=0||callbacks.GetProperty("UnsettledAccounts").GetInt32()!=0)throw new InvalidDataException("PRETRADE.PRESERVE.ACTUAL_RETIRED_AUTHORITY_AND_CAPACITY_REQUIRED");
  RequireReleasedBroker(x,account);
  if(g.GetProperty("AccountAlias").GetString()!=x.Subject.AccountId||g.GetProperty("PortfolioId").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture)!=x.Subject.PortfolioId||g.GetProperty("FundId").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture)!=x.Subject.FundId||g.GetProperty("ExactContract").GetString()!=x.Subject.Contract)throw new InvalidDataException("PRETRADE.PRESERVE.FOREIGN_GRANT");
  if(l.GetProperty("FinancialRevision").GetInt64()!=x.FinancialRevision||t.GetProperty("FinancialRevision").GetInt64()!=x.FinancialRevision||!t.GetProperty("Value").GetProperty("Balanced").GetBoolean()||l.GetProperty("Value").GetProperty("Balances").GetProperty("AvailableCash").GetDecimal()!=x.Cash||g.GetProperty("GrantId").GetGuid()!=x.GrantId)throw new InvalidDataException("PRETRADE.PRESERVE.ACTUAL_READBACK_LINEAGE_REQUIRED");
 }
 static void RequireReleasedBroker(PretradeFinancialInspection x,string account)
 {
  // Released epochs cannot use the current-owner history API. Read the genuine
  // original durable checkpoint and compare it with the live committed owner.
  var r=x.Evidence.GetProperty("ReleasedBroker");
  var own=r.GetProperty("Ownership").Deserialize<BrokerSubmissionOwnership>()??throw new InvalidDataException("PRETRADE.PRESERVE.RELEASED_OWNER_REQUIRED");
  var a=r.GetProperty("Account").Deserialize<BrokerAccountSnapshot>()??throw new InvalidDataException("PRETRADE.PRESERVE.RELEASED_ACCOUNT_REQUIRED");
  var c=r.GetProperty("Checkpoint").Deserialize<EmulatorLedgerCheckpoint>()??throw new InvalidDataException("PRETRADE.PRESERVE.DURABLE_CHECKPOINT_REQUIRED");
  var s=r.GetProperty("LedgerStatus").Deserialize<EmulatorOwnerCheckpointStatus>()??throw new InvalidDataException("PRETRADE.PRESERVE.COMMITTED_LEDGER_STATUS_REQUIRED");
  var observed=x.Evidence.GetProperty("Ownership").Deserialize<BrokerSubmissionOwnership>();
  var expectedScope="backtesting/"+x.Subject.RunId.ToString("N")+"/"+x.Subject.ControlGeneration.ToString(System.Globalization.CultureInfo.InvariantCulture);
  if(observed!=own||own.AccountAlias!=account||own.ExclusiveOwnerActive||own.OwnerEpoch<=0||c.SubmissionOwnerEpoch!=own.OwnerEpoch||c.ReleasedSubmissionEpoch!=own.OwnerEpoch||c.CommitRevision!=own.CommitRevision||c.Generation!=own.BrokerGeneration||c.AccountAlias!=account||c.IsolationScope!=expectedScope||s.AccountAlias!=account||s.CommitRevision!=c.CommitRevision||s.Generation!=c.Generation||s.Sequence!=c.Sequence||s.PendingCommit||string.IsNullOrWhiteSpace(s.EffectivePath)||c.Cash!=x.Cash||a.AccountAlias!=account||a.Currency!="USD"||!a.Complete||a.Generation!=c.Generation||a.SourceSequence!=c.CommitRevision||a.CashBalance!=x.Cash)
   throw new InvalidDataException("PRETRADE.PRESERVE.RELEASED_CHECKPOINT_LINEAGE_REQUIRED");
  if(c.Orders is null||c.Orders.Length!=0||c.Operations is null||c.Operations.Length!=0||c.Positions is null||c.Positions.Any(p=>p.SignedQuantity!=0)||a.Positions is null||a.Positions.Any(p=>p.SignedQuantity!=0)||c.Observations is null||c.Observations.Any(o=>o.Kind==FrameworkObservationKind.Execution)||c.SubmissionIdentities is{Length:>0}||c.PendingReplayOperations is{Length:>0}||c.Quarantines is{Length:>0}||c.HistoricalCashReconciliations is{Length:>0}||c.PositionRecoveries is{Length:>0}||c.Journal is null||c.Journal.LongLength!=c.Sequence||c.Journal.Where((e,i)=>e.Sequence!=i+1L).Any())
   throw new InvalidDataException("PRETRADE.PRESERVE.NESTED_FINANCIAL_EXPOSURE");
  var actualHash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(c)));
  if(!string.Equals(actualHash,r.GetProperty("LedgerHash").GetString(),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("PRETRADE.PRESERVE.COMMITTED_CHECKPOINT_HASH_REQUIRED");
 }
}
