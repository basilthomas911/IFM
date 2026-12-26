using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;
/// <summary>Chronological price/source facts, never desired fills or exit outcomes. Nullable native facts remain unavailable.</summary>
public sealed record ResearchPriceRow(string SourceEpoch,string Contract,DateOnly Date,long Row,long EventNs,decimal Price,bool? BullUpExtension=null,bool? BearDownExtension=null,long? BullDcRow=null,long? BearDcRow=null,long? AvailableNs=null);
public sealed record ResearchExecutionDisposition(string SnapshotHash,string CandidateId,long Row,long EventNs,string Decision,string Explanation);
public sealed record ResearchModeledTrade(string Model,string SnapshotHash,string CandidateId,EsDailyStrategyCode StrategyCode,string Contract,DateOnly Date,string SourceEpoch,long SignalRow,long SignalNs,long EntryRow,long EntryNs,long ExitRow,long ExitNs,decimal EntryPrice,decimal ExitPrice,int Direction,decimal TrailDistance,decimal? Target,string Reason,decimal Gross,decimal Costs,decimal Net,decimal Min,decimal Max,decimal LocalDrawdown)
{public long SignalDcRow {get;init;} public double LockedThreshold {get;init;}public decimal? EntryFraction {get;init;} public decimal? LogicalEntryTarget {get;init;} public decimal? BrokerFixedExitTarget {get;init;}}
public sealed record ResearchExecutionOutcome(string Model,string ModelSha256,IReadOnlyList<ResearchModeledTrade> Trades,IReadOnlyList<ResearchExecutionDisposition> Dispositions,decimal NetCash,bool HasOpenPosition,bool HasPendingEntry,bool ResearchSimulationOnly=true,bool FinancialActionsPerformed=false)
{public IReadOnlyList<ResearchRowState> Rows {get;init;}=[]; public string TapeState {get;init;}="Unqualified";public ResearchRowState? Tail {get;init;}public bool CompleteFlat=>TapeState=="CompleteFlat";}
public sealed record ResearchRowState(string SourceEpoch,string Contract,DateOnly Date,long Row,long EventNs,bool PositionOpen,bool PendingEntry,string? CandidateId,decimal Cash,decimal MarkedEquity,decimal Drawdown);
/// <summary>One-ES next-record research fills and the existing pure C# monitoring kernel. No strategy eligibility or broker ports.</summary>
public sealed class ResearchLegacyExecution
{
 public const string Model="LegacyResearchCompatibility.Execution.v1";
 public const string Definition="SourceEventTimeOnly;oneES;nextRawRecordMarketFill;MorningBullRequiredPositiveLogicalEntryCapStrictlyAboveFill;MorningBullBrokerAndMonitorFixedTargetNull;entryRowMonitored;stopThenNativeOrTargetThenCutoff;halfTotalRoundtripOpenMark;fullRoundtripClose;RT29.50Before20260701Else29.48;exitRowSignalAllowed;simultaneousRejectAll;noQueue;priceObservationWeight1;brokerLimitNotSimulated";
 public static string ModelSha256=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Model+"|"+Definition)));
 sealed record Pending(ResearchPreparedOpportunity Prepared,ResearchPriceRow Signal,long SignalNs,long DcRow,double Threshold,long FlattenNs);
 sealed class Open(Pending pending,ResearchPriceRow fill,EsDailyPositionMonitoring monitor,decimal costs){public Pending Pending=pending;public ResearchPriceRow Fill=fill;public EsDailyPositionMonitoring Monitor=monitor;public decimal Costs=costs,Min,Max,Peak,Drawdown;}
 readonly List<ResearchModeledTrade> trades=[];readonly List<ResearchExecutionDisposition> dispositions=[];
 readonly List<ResearchRowState> rows=[]; readonly Action<ResearchRowState>? rowObserver; readonly bool retainRows; decimal accountPeak;
 public ResearchLegacyExecution(Action<ResearchRowState>? rowObserver=null,bool retainRows=false){this.rowObserver=rowObserver;this.retainRows=retainRows;}Pending? pending;Open? open;ResearchPriceRow? previous;decimal cash;
 public ResearchExecutionOutcome Finish()
 {
  if(awaitingPrepared)throw new InvalidOperationException("RESEARCH.EXECUTION.CURRENT_ROW_OFFERS_NOT_COMPLETED");
  var tail=CurrentState;
  if(trades.Sum(t=>t.Net)!=cash||tail is{} final&&(final.Cash!=cash||final.PositionOpen!=(open is not null)||final.PendingEntry!=(pending is not null)||final.Drawdown<0||open is null&&final.MarkedEquity!=cash))throw new InvalidDataException("RESEARCH.EXECUTION.TAIL_ACCOUNTING_CONFLICT");
  return new(Model,ModelSha256,trades.ToArray(),dispositions.ToArray(),cash,open is not null,pending is not null){Rows=rows.ToArray(),Tail=tail,TapeState=previous is null?"EmptySource":open is not null?"IncompleteOpenPosition":pending is not null?"IncompletePendingEntry":"CompleteFlat"};
 }
 public void Observe(ResearchPriceRow row,IReadOnlyList<ResearchPreparedOpportunity>? preparedAtRow=null){Advance(row);AcceptPreparedAtCurrentRow(preparedAtRow??[]);}
 bool awaitingPrepared;
 public ResearchRowState? CurrentState=>previous is{} r?State(r):null;
 public void Advance(ResearchPriceRow row)
 {
  if(awaitingPrepared)throw new InvalidOperationException("RESEARCH.EXECUTION.CURRENT_ROW_OFFERS_NOT_COMPLETED");
  if(row.AvailableNs is{} availability&&availability!=row.EventNs)throw new NotSupportedException("RESEARCH.EXECUTION.SOURCE_EVENT_TIME_ONLY");
  if(row.Row<1||row.EventNs<1||row.Price<=0||row.Price%.25m!=0||string.IsNullOrWhiteSpace(row.SourceEpoch)||string.IsNullOrWhiteSpace(row.Contract)||row.AvailableNs is{} available&&available<row.EventNs)throw new InvalidDataException("RESEARCH.EXECUTION.RAW_SOURCE_ROW_REQUIRED");
  if(previous is{} prior&&(row.EventNs<prior.EventNs||row.Date==prior.Date&&row.Contract==prior.Contract&&row.SourceEpoch==prior.SourceEpoch&&row.Row!=prior.Row+1))throw new InvalidDataException("RESEARCH.EXECUTION.CHRONOLOGICAL_ORIGINAL_ROWS_REQUIRED");
  if(pending is{} p){pending=null;Fill(p,row);}
  if(open is not null)Mark(row);
  previous=row;awaitingPrepared=true;
 }
 public void AcceptPreparedAtCurrentRow(IReadOnlyList<ResearchPreparedOpportunity> offers)
 {
  if(!awaitingPrepared||previous is not{} row)throw new InvalidOperationException("RESEARCH.EXECUTION.ORIGINAL_CURRENT_ROW_REQUIRED");
  foreach(var offer in offers)RequirePrepared(offer,row);
  if(offers.Count>0){if(open is not null||pending is not null){foreach(var p2 in offers)Disposition(p2,row,"Busy","An earlier modeled position/next-row entry owns global one-ES capacity.");}else if(offers.Count>1){foreach(var p2 in offers)Disposition(p2,row,"Conflict","Simultaneous prepared instructions reject all; no tie-break or queued entry.");}else{var actual=offers[0];var s=actual.Snapshot;var cut=Need(s.ObservationCut);var wave=Wave(s);pending=new(actual,row,Integer(cut.SignalCreatedNs),Integer(Need(wave.Dc).SourceOrdinal),Number(wave.LockedThreshold),Integer(Need(s.InstrumentSession).FlattenNs));Disposition(actual,row,"PendingNextRecord","Actual prepared instruction awaits the next original raw record under the pinned research model.");}}
  var rowState=State(row);accountPeak=Math.Max(accountPeak,rowState.MarkedEquity); if(retainRows)rows.Add(rowState);rowObserver?.Invoke(rowState);awaitingPrepared=false;
 }
 ResearchRowState State(ResearchPriceRow row){var marked=cash+(open is{} held?held.Monitor.Direction*(row.Price-held.Fill.Price)*50m-held.Costs/2:0m);var peak=Math.Max(accountPeak,marked);return new(row.SourceEpoch,row.Contract,row.Date,row.Row,row.EventNs,open is not null,pending is not null,open?.Pending.Prepared.Instruction.CandidateId??pending?.Prepared.Instruction.CandidateId,cash,marked,peak-marked);} void Fill(Pending p,ResearchPriceRow row)
 {
  var a=p.Prepared;var i=a.Instruction;var code=a.Snapshot.Identity.StrategyCode;
  string? no=row.Date!=p.Signal.Date||row.Contract!=p.Signal.Contract||row.SourceEpoch!=p.Signal.SourceEpoch||row.Row!=p.Signal.Row+1?"Original next source record is unavailable.":row.EventNs<p.SignalNs?"Next raw record precedes causal signal availability.":row.EventNs>=i.ValidUntilNs||row.EventNs>=p.FlattenNs?"Next raw record falls outside the prepared entry interval.":null;
  if(no is null&&code!=EsDailyStrategyCode.MorningBull){var dc=code==EsDailyStrategyCode.AfternoonBullFade?row.BullDcRow:row.BearDcRow;if(dc is null)no="Current source wave identity is unavailable.";else if(dc!=p.DcRow)no="Original wave was replaced before next-record fill.";}
  if(no is null&&code==EsDailyStrategyCode.MorningBull){if(i.LogicalTarget is not{} logicalCap)throw new InvalidDataException("RESEARCH.EXECUTION.MORNING_BULL_LOGICAL_ENTRY_CAP_REQUIRED");if(i.OrderDirection*(logicalCap-row.Price)<=0)no="Next-record fill is at or beyond the prepared Morning Bull logical entry cap.";}
  if(no is not null){Disposition(a,row,"NoFill",no);return;}
  var costs=row.Date<new DateOnly(2026,7,1)?29.50m:29.48m;
  var input=new EsDailyFillProtectionInput(Id(i.CandidateId),Policy(code),row.Contract,row.Date,Id(row.SourceEpoch),i.OrderDirection,p.Signal.Row,p.SignalNs,p.Threshold,i.TrailDistance,code==EsDailyStrategyCode.MorningBull?null:i.LogicalTarget,Utc(i.ValidUntilNs),Utc(p.FlattenNs),i.DrawdownUsd,code==EsDailyStrategyCode.MorningBull);
  var monitor=EsDailyMonitoring.Start(input,Id(i.CandidateId+"/modeled-fill"),row.Price,row.EventNs,row.Row,i.TrailDistance,true,Utc(p.FlattenNs),costs/2);
  if(monitor.ExitReason is not null){Disposition(a,row,"NoFill",monitor.ExitReason);return;}
  open=new(p,row,monitor,costs);Disposition(a,row,"ModeledFill","Next original raw record supplies the research market fill; no broker limit execution is claimed.");
 }
 void Mark(ResearchPriceRow row)
 {
  var o=open!;var code=o.Pending.Prepared.Snapshot.Identity.StrategyCode;
  if(row.SourceEpoch!=o.Fill.SourceEpoch||row.Contract!=o.Fill.Contract||row.Date!=o.Fill.Date)throw new InvalidDataException("RESEARCH.EXECUTION.OPEN_POSITION_SOURCE_DISCONTINUITY");
  if(code==EsDailyStrategyCode.MorningBull&&row.BullUpExtension is null||code==EsDailyStrategyCode.MorningBear&&row.BearDownExtension is null)throw new InvalidDataException("RESEARCH.EXECUTION.CAUSAL_EXTENSION_FACT_REQUIRED");
  var mark=o.Monitor.Direction*(row.Price-o.Fill.Price)*50m-o.Costs/2;
  Marks(o,mark);
  o.Monitor=EsDailyMonitoring.Observe(o.Monitor,new(Id(row.SourceEpoch),row.Contract,row.Date,row.Row,row.EventNs,row.Price,1,row.BullUpExtension==true,1,row.BearDownExtension==true,-1));
  if(o.Monitor.ExitReason is null)return;
  var gross=o.Monitor.Direction*(row.Price-o.Fill.Price)*50m;var net=gross-o.Costs;Marks(o,net);cash+=net;
  var a=o.Pending.Prepared;
  trades.Add(new(Model,a.Snapshot.SnapshotHash!,a.Instruction.CandidateId,code,row.Contract,row.Date,row.SourceEpoch,o.Pending.Signal.Row,o.Pending.SignalNs,o.Fill.Row,o.Fill.EventNs,row.Row,row.EventNs,o.Fill.Price,row.Price,o.Monitor.Direction,o.Monitor.TrailDistance,o.Monitor.Target,o.Monitor.ExitReason,gross,o.Costs,net,o.Min,o.Max,o.Drawdown){SignalDcRow=o.Pending.DcRow,LockedThreshold=o.Pending.Threshold,EntryFraction=a.Entry.Fraction,LogicalEntryTarget=a.Instruction.LogicalTarget,BrokerFixedExitTarget=code is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.MorningBear?null:o.Monitor.Target});
  Disposition(a,row,"Closed",o.Monitor.ExitReason);open=null;
 }
 static void Marks(Open o,decimal mark){o.Min=Math.Min(o.Min,mark);o.Max=Math.Max(o.Max,mark);o.Peak=Math.Max(o.Peak,mark);o.Drawdown=Math.Max(o.Drawdown,o.Peak-mark);}
 static void RequirePrepared(ResearchPreparedOpportunity a,ResearchPriceRow row)
 {
  var s=a.Snapshot;var i=a.Instruction;var cut=Need(s.ObservationCut);var instrument=Need(s.InstrumentSession);
  if(a.Selection.BusinessDecision!=EsDailyBusinessDecision.Selected||a.Composition.BusinessDecision!=EsDailyBusinessDecision.Composed||a.Risk.BusinessDecision!=EsDailyBusinessDecision.RiskApproved||new[]{a.Selection,a.Composition,a.Risk}.Any(d=>d.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||d.Identity!=s.Identity||d.SnapshotHash!=s.SnapshotHash)||EsDailySelectedNativeEntryCodec.Read(a.Selection)!=a.Entry||EsDailyComposedCandidateCodec.Read(a.Composition)!=i||i.SelectionDecisionId!=a.Selection.DecisionId||i.SnapshotHash!=s.SnapshotHash||a.Entry.SnapshotHash!=s.SnapshotHash||i.MaximumUnits!=1||i.Multiplier!=50m||i.Tick!=.25m)throw new InvalidDataException("RESEARCH.EXECUTION.ACTUAL_PREPARED_CHAIN_REQUIRED");
  if(Need(instrument.Contract)!=row.Contract||Need(instrument.ValueDate)!=row.Date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)||Need(cut.SourceEpoch)!=row.SourceEpoch||Integer(cut.SourceOrdinal)!=row.Row||Integer(cut.SignalCreatedNs)!=(row.AvailableNs??row.EventNs)||a.Entry.Ordinal!=row.Row||a.Entry.Price!=row.Price)throw new InvalidDataException("RESEARCH.EXECUTION.PREPARED_ORIGINAL_SOURCE_BINDING_REQUIRED");
 }
 void Disposition(ResearchPreparedOpportunity a,ResearchPriceRow row,string decision,string explanation)=>dispositions.Add(new(a.Snapshot.SnapshotHash!,a.Instruction.CandidateId,row.Row,row.EventNs,decision,explanation));
 static string Policy(EsDailyStrategyCode c)=>c switch{EsDailyStrategyCode.MorningBull=>EsDailyPolicyIds.Morning,EsDailyStrategyCode.MorningBear=>EsDailyPolicyIds.MorningBear,EsDailyStrategyCode.AfternoonBullFade=>EsDailyPolicyIds.BullFade,EsDailyStrategyCode.AfternoonBearExtension=>EsDailyPolicyIds.BearExtension,_=>throw new InvalidDataException("RESEARCH.EXECUTION.UNKNOWN_STRATEGY")};
 static EsDailyWaveFacts Wave(EsDailyStrategySnapshot s)=>s.Identity.StrategyCode switch{EsDailyStrategyCode.MorningBull=>Need(Need(s.MorningBull).Wave),EsDailyStrategyCode.MorningBear=>Need(Need(s.MorningBear).Wave),EsDailyStrategyCode.AfternoonBullFade=>Need(Need(s.AfternoonBullFade).Wave),EsDailyStrategyCode.AfternoonBearExtension=>Need(Need(s.AfternoonBearExtension).Wave),_=>throw new InvalidDataException("RESEARCH.EXECUTION.UNKNOWN_STRATEGY")};
 static T Need<T>(EsDailyField<T> field)where T:class=>field.Status==EsDailyFieldStatus.Present&&field.Value is{}v?v:throw new InvalidDataException("RESEARCH.EXECUTION.REQUIRED_INSTRUCTION_FACT_MISSING");
 static long Integer(EsDailyField<EsDailyNumber> f){var n=Need(f);return n.NumericType==EsDailyNumericType.Int64?long.Parse(n.ExactText!,CultureInfo.InvariantCulture):throw new InvalidDataException("RESEARCH.EXECUTION.INT64_REQUIRED");}
 static double Number(EsDailyField<EsDailyNumber> f){var n=Need(f);return n.NumericType switch{EsDailyNumericType.Float64=>BitConverter.UInt64BitsToDouble(ulong.Parse(n.BitsHex!,NumberStyles.HexNumber,CultureInfo.InvariantCulture)),EsDailyNumericType.Float32=>BitConverter.UInt32BitsToSingle(uint.Parse(n.BitsHex!,NumberStyles.HexNumber,CultureInfo.InvariantCulture)),_=>double.Parse(n.ExactText!,CultureInfo.InvariantCulture)};}
 static Guid Id(string value)=>new(SHA256.HashData(Encoding.UTF8.GetBytes(Model+"|"+value)).AsSpan(0,16));
 static DateTime Utc(long ns)=>DateTime.UnixEpoch.AddTicks(ns/100);
}










