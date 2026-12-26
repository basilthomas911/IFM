using System.Collections.Immutable;
using System.Globalization;
using Ifm.ResearchCausalSnapshots;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
partial class Program {
 static IReadOnlyList<EsDailySnapshotAuxiliaryPublication> Auxiliary(ResearchSignalSourceContext context,ResearchCorpusSessionInput input,EsDailySnapshotAuxiliaryPublication historyFields,ResearchPolicyProjection policy,ResearchMissingMarketModel market,ResearchPolicyRecipe recipe,ResearchLegacyExecution simulation,Dictionary<string,ResearchPreparedOpportunity> retained){
  var state=simulation.CurrentState??throw new InvalidOperationException("Source row must advance before snapshot publication.");ResearchPortfolioExposure? exposure=null;
  if(state.CandidateId is{} id){var actual=retained[id];var risk=EsDailySnapshotRiskProposalCodec.Read(actual.Risk);var r=risk.Sizing.Requirements!;exposure=ResearchActualRequirementsProjection.Exposure(id,actual.Snapshot.Identity.StrategyCode,actual.Instruction.OrderDirection,r,state.PendingEntry);}
  var portfolio=ResearchPortfolioScopeProjection.Create(new(),recipe,state.Cash,state.MarkedEquity,state.PositionOpen,state.PendingEntry,exposure);
  var indicators=context.CurrentCohort is{} cohort?ResearchIndicatorSnapshotFields.Create(cohort,input.Scope.TradesSha256,context.Tick.OriginalRow):new EsDailyIndicatorFacts();
  var session=new EsDailyInstrumentSession{Contract=T(input.Contract),ValueDate=T(input.ValueDate.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)),ExchangeTimezone=T(input.Scope.ExchangeTimezone),CalendarId=T("Research.DeclaredSourceSession.v1"),CalendarVersion=T(input.Scope.TradesSha256),RthStartNs=N(input.RthOpenNs),RthEndNs=N(input.RthEndNs),FlattenNs=N(input.FlattenNs),IsTradingSession=F(new EsDailyFlag(true)),IsHoliday=F(new EsDailyFlag(false)),IsShortened=F(new EsDailyFlag(input.Shortened)),TickSize=D(.25m),Multiplier=D(50),Currency=T("USD")};
  var current=ResearchModeledSnapshotFacts.Market(market,policy,context.Tick.EventNs,context.Tick.OriginalRow,context.Tick.Price,indicators,session);current=ResearchModeledSnapshotFacts.Portfolio(current,recipe,context.Tick.EventNs,portfolio.AvailableCash,portfolio.RiskCapital,portfolio.Limits,portfolio.Usage);
  return[current,historyFields];
 }
 static EsDailyField<EsDailyNumber> N(long v)=>F(new EsDailyNumber(EsDailyNumericType.Int64,"ns-or-source-count","Research.DeclaredReadOnlySourceFacts.v1",ExactText:v.ToString(CultureInfo.InvariantCulture)));
 static EsDailyField<EsDailyNumber> D(decimal v)=>F(new EsDailyNumber(EsDailyNumericType.Decimal,"points-or-multiplier","Research.DeclaredReadOnlySourceFacts.v1",ExactText:v.ToString(CultureInfo.InvariantCulture)));
 static EsDailyField<EsDailyNumber> B(double v)=>F(new EsDailyNumber(EsDailyNumericType.Float64,"ratio-or-threshold","Research.OriginalFrozenCalibration.v1",BitsHex:BitConverter.DoubleToUInt64Bits(v).ToString("x16",CultureInfo.InvariantCulture)));
}




