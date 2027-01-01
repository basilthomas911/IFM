namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;

/// <summary>Single deterministic branch-local pass; no IO, history scan, hashing or serialization.</summary>
public static class EsDailyStrategyRouter
{
 static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
 public static EsDailyStrategyRoutingResult Route(EsDailyStrategyRouterInput input)
 {
  var result=RouteCore(input);
  if(!result.IsSelected)return result;
  var local=TimeZoneInfo.ConvertTime(input.GeneratedAt,Eastern);
  var window=result.Purpose==EsDailyRoutePurpose.ManageExisting?$"session continuation [{TimeZoneInfo.ConvertTime(input.SessionOpen,Eastern):HH:mm}, {TimeZoneInfo.ConvertTime(input.EffectiveFlatten,Eastern):HH:mm})":EsDailyStrategyEntryWindows.Describe(result.Strategy!.Value);
  var evidence=result.Description[(result.Description.IndexOf(". ",StringComparison.Ordinal)+2)..];
  return result with{Description=$"{result.Strategy} selected for {result.Purpose}: event generated {local:HH:mm:ss.fffffff} ET is inside required {window} ET. {evidence}"};
 }
 static EsDailyStrategyRoutingResult RouteCore(EsDailyStrategyRouterInput input)
 {
  ArgumentNullException.ThrowIfNull(input);
  if(input.SourceEventId==Guid.Empty || input.GeneratedAt==default || !input.SessionKnown || input.SessionOpen==default || input.EffectiveFlatten<=input.SessionOpen)
   return Error("EVENT_SESSION_UNAVAILABLE","Routing failed. Source identity, generated time or authoritative session interval is unavailable.");
  var local=TimeZoneInfo.ConvertTime(input.GeneratedAt,Eastern);
  if(DateOnly.FromDateTime(local.DateTime)!=input.TradingValueDate)
   return Error("VALUE_DATE_MISMATCH",$"Routing failed. Event date {local:yyyy-MM-dd} differs from trading value date {input.TradingValueDate:yyyy-MM-dd}.");
  if(!input.IsTradingSession || input.GeneratedAt<input.SessionOpen || input.GeneratedAt>=input.EffectiveFlatten || local.TimeOfDay<EsDailyStrategyEntryWindows.EvaluationStart || local.TimeOfDay>=EsDailyStrategyEntryWindows.NormalFlatten)
   return None("OUTSIDE_EVALUATION_INTERVAL",$"No strategy. Event {local:HH:mm:ss.fffffff} ET is outside the configured session evaluation interval.");
  if(input.SourceScopeConflict is {} conflict)return Error("SOURCE_SCOPE_CONFLICT","Routing failed. "+conflict);
  if(string.IsNullOrWhiteSpace(input.Contract) || !ValidBinding(input.FinancialBinding) || input.Financial is not {} f)
   return Error("FINANCIAL_UNAVAILABLE","Routing failed. Exact contract or bound cached financial state is unavailable; flatness cannot be assumed.");
  if(f.Binding!=input.FinancialBinding || f.Revision<=0)
   return Error("FINANCIAL_BINDING_MISMATCH","Routing failed. Cached financial Run, broker, account, owner generation or revision differs from the active binding.");
  if(f.TradingValueDate!=input.TradingValueDate)return Error("FINANCIAL_VALUE_DATE_MISMATCH",$"Routing failed. Financial publication value date {f.TradingValueDate?.ToString("yyyy-MM-dd")??"unavailable"} differs from event trading value date {input.TradingValueDate:yyyy-MM-dd}.",f.Revision);
  if(!Enum.IsDefined(f.State) || f.EsOpenPositionCount<0 || f.EsPendingOperationCount<0 || f.EsOpenPositionCount>1 || decimal.Truncate(f.SignedQuantity)!=f.SignedQuantity)
   return Error("FINANCIAL_INCONSISTENT","Routing failed. Cached ES exposure/operation counts, quantity or status violates the single-position contract.",f.Revision);
  if(f.State is EsDailyRouterFinancialState.RecoveryPending or EsDailyRouterFinancialState.Unavailable)
   return Error("FINANCIAL_NOT_NORMAL",$"Routing failed. Financial state is {f.State}; strategy execution remains blocked. {f.Reason}",f.Revision);
  if(f.AuthorityRefreshPending)
  {
   if(f.State==EsDailyRouterFinancialState.Flat&&(f.SignedQuantity!=0||f.EsOpenPositionCount!=0)||
    f.State==EsDailyRouterFinancialState.Open&&(f.SignedQuantity==0||f.EsOpenPositionCount!=1||f.PositionOwner is not {} pendingOwner||!Enum.IsDefined(pendingOwner)||string.IsNullOrWhiteSpace(f.PositionContract)||string.IsNullOrWhiteSpace(f.PositionClockId)||string.IsNullOrWhiteSpace(f.PositionWaveId)||string.IsNullOrWhiteSpace(f.PositionPolicyVersion)))
    return Error("POSITION_OWNER_INCONSISTENT","Routing failed. A refreshing financial publication still requires consistent actual position ownership and quantity.",f.Revision);
   return new(EsDailyRouteKind.BlockedNoTrade,"FINANCIAL_AUTHORITY_REFRESH_PENDING",$"No Trade. Account '{f.Binding.Account}' financial publication is refreshing after a known financial change; observed position {f.State}, quantity {f.SignedQuantity}, operation {f.PendingOperationId?.ToString()??"none"}. {f.Reason}; independent protection continues.",FinancialRevision:f.Revision);
  }
  // Pending ownership takes precedence even when an entry/close is partially filled.
  if(f.EsPendingOperationCount>0 || f.State is EsDailyRouterFinancialState.EntryPending or EsDailyRouterFinancialState.ExitPending)
   return new(EsDailyRouteKind.BlockedNoTrade,"FINANCIAL_OPERATION_PENDING",$"No Trade. Account '{f.Binding.Account}' has {f.State}, quantity {f.SignedQuantity}, pending operation {f.PendingOperationId?.ToString()??"unresolved"}, ticket '{f.BrokerTicket??"awaiting acceptance"}'; another entry requires confirmed flat with no unresolved ES operation.",FinancialRevision:f.Revision);
  if(f.SignedQuantity!=0 || f.EsOpenPositionCount!=0)
  {
   if(f.State!=EsDailyRouterFinancialState.Open || f.SignedQuantity==0 || f.EsOpenPositionCount!=1 || f.PositionOwner is not {} owner || !Enum.IsDefined(owner) || string.IsNullOrWhiteSpace(f.PositionContract) || string.IsNullOrWhiteSpace(f.PositionClockId) || string.IsNullOrWhiteSpace(f.PositionWaveId) || string.IsNullOrWhiteSpace(f.PositionPolicyVersion))
    return Error("POSITION_OWNER_INCONSISTENT","Routing failed. Existing exposure lacks one consistent position owner, exact contract, policy, clock and wave lineage.",f.Revision);
   if(f.PositionContract!=input.Contract)
    return None("OWNER_CONTRACT_NONMATCH",$"No strategy. Existing {f.PositionContract} belongs to {owner}; {input.Contract} cannot open a competing contract or supply continuation facts.",f.Revision);
   var wave=IsBull(owner)?input.Bull:input.Bear;
   if(wave is null)return Match(owner,null,EsDailyRoutePurpose.ManageExisting,f.Revision);
   if(wave.State==EsDailyRouterFactState.KnownAbsent || wave.EventMatchesLineage==false || wave.ClockId is {} clock && clock!=f.PositionClockId || wave.WaveId is {} waveId && waveId!=f.PositionWaveId)
    return None("OWNER_LINEAGE_NONMATCH",$"No strategy. Event does not match {owner} clock '{f.PositionClockId}', wave '{f.PositionWaveId}'; independent protection continues.",f.Revision);
   return Match(owner,wave,EsDailyRoutePurpose.ManageExisting,f.Revision);
  }
  if(f.State!=EsDailyRouterFinancialState.Flat)
   return Error("FLAT_STATE_INCONSISTENT","Routing failed. Zero ES exposure without pending operations must be explicitly confirmed Flat.",f.Revision);
  var time=local.TimeOfDay;
  if(time<EsDailyStrategyEntryWindows.EvaluationStart || time>=EsDailyStrategyEntryWindows.NormalFlatten)
   return None("OUTSIDE_ENTRY_HORIZON","No strategy. Event is outside the 09:30–15:45 ET entry horizons.",f.Revision);
  if(time>=EsDailyStrategyEntryWindows.MorningEnd && time<EsDailyStrategyEntryWindows.AfternoonStart)
   return None("MIDDAY_NO_ENTRY","No strategy. Confirmed-flat account has no new-entry horizon between 11:00 and 13:30 ET.",f.Revision);
  if(((input.Enabled|input.UnknownEnabledStrategies) & ~EsDailyEnabledStrategies.All)!=0)
   return Error("CONFIGURATION_INVALID","Routing failed. Enabled configuration contains an unsupported strategy bit.",f.Revision);
  if(time<EsDailyStrategyEntryWindows.MorningEnd)return SelectOne(input,EsDailyStrategyCode.MorningBull,EsDailyStrategyCode.MorningBear,f.Revision);
  return time<EsDailyStrategyEntryWindows.BullFadeEnd
   ?SelectOne(input,EsDailyStrategyCode.AfternoonBullFade,EsDailyStrategyCode.AfternoonBearExtension,f.Revision)
   :Candidate(input,EsDailyStrategyCode.AfternoonBearExtension,f.Revision);
 }
 static EsDailyStrategyRoutingResult SelectOne(EsDailyStrategyRouterInput input,EsDailyStrategyCode bullStrategy,EsDailyStrategyCode bearStrategy,long revision)
 {
   var bull=Candidate(input,bullStrategy,revision);
   var bear=Candidate(input,bearStrategy,revision);
   if(bull.Kind==EsDailyRouteKind.Error)return bull;
   if(bear.Kind==EsDailyRouteKind.Error)return bear;
   if(bull.IsSelected && bear.IsSelected)
    return Error("AMBIGUOUS_SELECTION",$"Strategy Error — Routing. {bullStrategy} and {bearStrategy} both match their native-clock/DC evidence; exactly one strategy is required. No workflow was executed.",revision);
   return bull.IsSelected?bull:bear.IsSelected?bear:None("NO_MATCHING_STRATEGY",$"No strategy. {bull.Description} {bear.Description}",revision);
 }
 public static bool ValidBinding(EsDailyRouterFinancialBinding? b)=>b is not null && !string.IsNullOrWhiteSpace(b.RuntimeId) && !string.IsNullOrWhiteSpace(b.Broker) && !string.IsNullOrWhiteSpace(b.Account) && b.OwnerGeneration!=Guid.Empty;
 static EsDailyStrategyRoutingResult Candidate(EsDailyStrategyRouterInput input,EsDailyStrategyCode strategy,long revision)
 {
  var flag=(EsDailyEnabledStrategies)(1<<(int)strategy);
  if((input.UnknownEnabledStrategies&flag)!=0)
  {
   var evidence=Match(strategy,IsBull(strategy)?input.Bull:input.Bear,EsDailyRoutePurpose.Entry,revision);
   return evidence.Kind is EsDailyRouteKind.None or EsDailyRouteKind.Error?evidence:Error("CONFIGURATION_ENABLEMENT_UNAVAILABLE",$"Routing failed. {strategy} may match but its captured Enabled value is unavailable; no strategy may be selected by assuming enablement.",revision);
  }
  return (input.Enabled&flag)==0?None("STRATEGY_DISABLED",$"{strategy} is disabled for new entries.",revision):Match(strategy,IsBull(strategy)?input.Bull:input.Bear,EsDailyRoutePurpose.Entry,revision);
 }
 static EsDailyStrategyRoutingResult Match(EsDailyStrategyCode strategy,EsDailyRouterWave? wave,EsDailyRoutePurpose purpose,long revision)
 {
  if(wave is null)return Error("ROUTING_WAVE_UNAVAILABLE",$"Routing failed. {strategy} native wave publication is unavailable.",revision);
  if(wave.State==EsDailyRouterFactState.KnownAbsent || wave.EventMatchesLineage==false)
   return None("WAVE_NONMATCH",$"{strategy} has no matching event/native wave; no workflow was evaluated.",revision);
  if(wave.State!=EsDailyRouterFactState.Available || wave.EventMatchesLineage is null || string.IsNullOrWhiteSpace(wave.ClockId) || string.IsNullOrWhiteSpace(wave.WaveId) || wave.Direction is null)
   return Error("ROUTING_WAVE_UNAVAILABLE",$"Routing failed. {strategy} requires its matching native clock, wave identity and direction; required values are unavailable.",revision);
  var direction=IsBull(strategy)?1:-1;
  if(wave.Direction is not (1 or -1))return Error("WAVE_DIRECTION_INVALID",$"Routing failed. {strategy} source wave direction {wave.Direction} is neither Up (+1) nor Down (-1).",revision);
  if(wave.Direction!=direction)return None("DIRECTION_NONMATCH",$"{strategy} source wave is {(wave.Direction==1?"Up":"Down")}; target requires {(direction==1?"Up":"Down")}.",revision);
  var binary=wave.DcEma20Binary64.HasValue || wave.DcEma50Binary64.HasValue || wave.DcEma200Binary64.HasValue;
  string actual;string values;
  if(binary)
  {
   if(wave.DcEma20Binary64 is not {} a || wave.DcEma50Binary64 is not {} b || wave.DcEma200Binary64 is not {} c)
    return Error("DC_COHORT_UNAVAILABLE",$"Routing failed. {strategy} original binary64 DC EMA20/50/200 cohort is unavailable.",revision);
   if(!double.IsFinite(a)||!double.IsFinite(b)||!double.IsFinite(c)||a<=0||b<=0||c<=0)
    return Error("DC_COHORT_INVALID",$"Routing failed. {strategy} original DC EMA values must be positive and finite.",revision);
   actual=a>b&&b>c?"Strongly Bullish":a<b&&b<c?"Strongly Bearish":"Rangebound";
   values=$"{a:R}/{b:R}/{c:R}";
  }
  else
  {
   if(wave.DcEma20 is not {} a || wave.DcEma50 is not {} b || wave.DcEma200 is not {} c)
    return Error("DC_COHORT_UNAVAILABLE",$"Routing failed. {strategy} original DC EMA20/50/200 cohort is unavailable.",revision);
   if(a<=0||b<=0||c<=0)return Error("DC_COHORT_INVALID",$"Routing failed. {strategy} original DC EMA values ({a}/{b}/{c}) must be positive.",revision);
   actual=a>b&&b>c?"Strongly Bullish":a<b&&b<c?"Strongly Bearish":"Rangebound";
   values=$"{a}/{b}/{c}";
  }
  var required=direction==1?"Strongly Bullish":"Strongly Bearish";
  if(actual!=required)return None("EMA_STATE_NONMATCH",$"Target {strategy} not eligible. Source original DC EMA State: '{actual}' ({values}) does not match target: '{required}'.",revision);
  return new(EsDailyRouteKind.Selected,"STRATEGY_SELECTED",$"{strategy} selected for {purpose}. Clock '{wave.ClockId}', wave '{wave.WaveId}', {(direction==1?"Up":"Down")} direction and original DC EMA State '{actual}' ({values}) match the route.",strategy,purpose,revision);
 }
 static bool IsBull(EsDailyStrategyCode strategy)=>strategy is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;
 static EsDailyStrategyRoutingResult Error(string code,string description,long? revision=null)=>new(EsDailyRouteKind.Error,code,description,FinancialRevision:revision);
 static EsDailyStrategyRoutingResult None(string code,string description,long? revision=null)=>new(EsDailyRouteKind.None,code,description,FinancialRevision:revision);
}



