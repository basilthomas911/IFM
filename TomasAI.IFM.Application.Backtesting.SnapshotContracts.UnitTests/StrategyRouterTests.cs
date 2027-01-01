using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;

namespace TomasAI.IFM.Application.Backtesting.SnapshotContracts.UnitTests;

public sealed partial class StrategyRouterTests
{
 static readonly EsDailyRouterFinancialBinding Binding=new("run-one","Emulator","paper-account",Guid.Parse("d7bb1217-71f4-47a6-ad90-c5f5e3aba001"));
 static DateTimeOffset At(string time)=>DateTimeOffset.Parse($"2026-11-09T{time}-05:00",System.Globalization.CultureInfo.InvariantCulture);
 static EsDailyRouterWave Bull()=>new(){State=EsDailyRouterFactState.Available,EventMatchesLineage=true,ClockId="bull-clock",WaveId="bull-wave",Direction=1,DcInRegularSession=true,DcEma20=102,DcEma50=101,DcEma200=100};
 static EsDailyRouterWave Bear()=>new(){State=EsDailyRouterFactState.Available,EventMatchesLineage=true,ClockId="bear-clock",WaveId="bear-wave",Direction=-1,DcInRegularSession=true,DcEma20=100,DcEma50=101,DcEma200=102};
 static EsDailyRouterWave Absent()=>new(){State=EsDailyRouterFactState.KnownAbsent};
 static EsDailyRouterFinancialPublication Flat()=>new(){Binding=Binding,Revision=7,TradingValueDate=new(2026,11,9),State=EsDailyRouterFinancialState.Flat};
 static EsDailyStrategyRouterInput Input(string time="09:30:00")=>new(){SourceEventId=Guid.NewGuid(),GeneratedAt=At(time),TradingValueDate=new(2026,11,9),SessionKnown=true,SessionOpen=At("09:30:00"),EffectiveFlatten=At("15:45:00"),Contract="ES20261218",FinancialBinding=Binding,Financial=Flat(),Bull=Bull(),Bear=Absent()};
 static EsDailyRouterFinancialPublication Open(EsDailyStrategyCode owner)=>Flat() with{State=EsDailyRouterFinancialState.Open,SignedQuantity=owner==EsDailyStrategyCode.MorningBull?1:-1,EsOpenPositionCount=1,PositionOwner=owner,PositionContract="ES20261218",PositionClockId=owner is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade?"bull-clock":"bear-clock",PositionWaveId=owner is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade?"bull-wave":"bear-wave",PositionPolicyVersion="retained-policy-v1"};
 static void IsError(EsDailyStrategyRouterInput input,string code){var r=EsDailyStrategyRouter.Route(input);Assert.Equal(EsDailyRouteKind.Error,r.Kind);Assert.Equal(code,r.Code);Assert.Null(r.Strategy);Assert.Null(r.Purpose);}

 [Theory]
 [InlineData("09:29:59.9999999",null)]
 [InlineData("09:30:00",EsDailyStrategyCode.MorningBull)]
 [InlineData("10:59:59.9999999",EsDailyStrategyCode.MorningBull)]
 [InlineData("11:00:00",null)]
 [InlineData("13:29:59.9999999",null)]
 [InlineData("13:30:00",EsDailyStrategyCode.AfternoonBullFade)]
 [InlineData("14:59:59.9999999",EsDailyStrategyCode.AfternoonBullFade)]
 [InlineData("15:00:00",EsDailyStrategyCode.AfternoonBearExtension)]
 [InlineData("15:44:59.9999999",EsDailyStrategyCode.AfternoonBearExtension)]
 [InlineData("15:45:00",null)]
 [InlineData("16:00:00",null)]
 public void Entry_windows_have_exact_inclusive_exclusive_boundaries(string time,EsDailyStrategyCode? expected)
 {
  var input=Input(time);if(time.StartsWith("15:",StringComparison.Ordinal))input=input with{Bull=Absent(),Bear=Bear()};
  var result=EsDailyStrategyRouter.Route(input);
  Assert.Equal(expected,result.Strategy);Assert.Equal(expected is null?EsDailyRouteKind.None:EsDailyRouteKind.Selected,result.Kind);
  Assert.Equal(expected is null?null:EsDailyRoutePurpose.Entry,result.Purpose);
 }
 [Fact] public void Two_native_clocks_can_both_match_and_must_error()=>IsError(Input() with{Bear=Bear()},"AMBIGUOUS_SELECTION");
 [Fact] public void Missing_other_potential_morning_candidate_cannot_be_assumed_absent()=>IsError(Input() with{Bear=new()},"ROUTING_WAVE_UNAVAILABLE");
 [Fact] public void Disabled_other_candidate_does_not_require_its_data(){var r=EsDailyStrategyRouter.Route(Input() with{Bear=new(),Enabled=EsDailyEnabledStrategies.MorningBull});Assert.Equal(EsDailyStrategyCode.MorningBull,r.Strategy);}
 [Fact] public void Morning_bear_is_selected_by_its_own_frozen_DC(){var r=EsDailyStrategyRouter.Route(Input() with{Bull=Absent(),Bear=Bear()});Assert.Equal(EsDailyStrategyCode.MorningBear,r.Strategy);}
 [Theory]
 [InlineData("09:30:00")][InlineData("13:30:00")][InlineData("15:00:00")]
 public void All_disabled_is_none_without_reading_wave_inputs(string time){var r=EsDailyStrategyRouter.Route(Input(time) with{Enabled=EsDailyEnabledStrategies.None,Bull=new(),Bear=new()});Assert.Equal(EsDailyRouteKind.None,r.Kind);}
 [Fact] public void Afternoon_bull_requires_shared_window_bear_evidence_unless_disabled(){IsError(Input("13:30:00") with{Bear=new()},"ROUTING_WAVE_UNAVAILABLE");var r=EsDailyStrategyRouter.Route(Input("13:30:00") with{Bear=new(),Enabled=EsDailyEnabledStrategies.AfternoonBullFade});Assert.Equal(EsDailyStrategyCode.AfternoonBullFade,r.Strategy);}
 [Fact] public void Afternoon_bear_does_not_require_bull_inputs(){var r=EsDailyStrategyRouter.Route(Input("15:00:00") with{Bull=new(),Bear=Bear()});Assert.Equal(EsDailyStrategyCode.AfternoonBearExtension,r.Strategy);}
 [Fact] public void Nonmatching_direction_does_not_require_ema(){var r=EsDailyStrategyRouter.Route(Input() with{Bull=Bull() with{Direction=-1,DcEma20=null,DcEma50=null,DcEma200=null}});Assert.Equal(EsDailyRouteKind.None,r.Kind);}
 [Theory][InlineData(102,102,100)][InlineData(100,101,99)][InlineData(100,101,102)]
 public void Nonbullish_ema_ordering_is_known_nonmatch(decimal e20,decimal e50,decimal e200){var r=EsDailyStrategyRouter.Route(Input() with{Bull=Bull() with{DcEma20=e20,DcEma50=e50,DcEma200=e200}});Assert.Equal(EsDailyRouteKind.None,r.Kind);Assert.Contains("does not match target",r.Description);}
 [Fact] public void Null_candidate_wave_is_error_not_exception()=>IsError(Input() with{Bull=null!},"ROUTING_WAVE_UNAVAILABLE");
 [Fact] public void Null_continuation_wave_is_error_not_exception()=>IsError(Input() with{Financial=Open(EsDailyStrategyCode.MorningBull),Bull=null!},"ROUTING_WAVE_UNAVAILABLE");
 [Fact] public void Missing_matching_dc_ema_is_error()=>IsError(Input() with{Bull=Bull() with{DcEma20=null}},"DC_COHORT_UNAVAILABLE");
 [Fact] public void Invalid_dc_ema_is_error()=>IsError(Input() with{Bull=Bull() with{DcEma20=0}},"DC_COHORT_INVALID");
 [Fact] public void Invalid_direction_is_error()=>IsError(Input() with{Bull=Bull() with{Direction=0}},"WAVE_DIRECTION_INVALID");
 [Fact] public void Original_pre_RTH_DC_does_not_reject_current_RTH_trigger(){var r=EsDailyStrategyRouter.Route(Input() with{Bull=Bull() with{DcInRegularSession=false}});Assert.Equal(EsDailyRouteKind.Selected,r.Kind);}
 [Theory][InlineData("09:29:59")][InlineData("15:45:00")]
 public void Outside_session_does_not_require_financial_or_strategy_inputs(string time){var r=EsDailyStrategyRouter.Route(Input(time) with{Financial=null,FinancialBinding=null,Bull=new(),Bear=new()});Assert.Equal(EsDailyRouteKind.None,r.Kind);}
 [Fact] public void Midday_flat_does_not_require_strategy_or_enablement(){var r=EsDailyStrategyRouter.Route(Input("12:00:00") with{Bull=new(),Bear=new(),Enabled=(EsDailyEnabledStrategies)255});Assert.Equal("MIDDAY_NO_ENTRY",r.Code);}
 [Fact] public void Missing_financial_even_midday_is_error()=>IsError(Input("12:00:00") with{Financial=null},"FINANCIAL_UNAVAILABLE");
 [Fact] public void Calendar_holiday_none_without_financial(){var r=EsDailyStrategyRouter.Route(Input() with{IsTradingSession=false,Financial=null});Assert.Equal(EsDailyRouteKind.None,r.Kind);}
 [Fact] public void Early_calendar_flatten_is_authoritative(){var r=EsDailyStrategyRouter.Route(Input("12:45:00") with{EffectiveFlatten=At("12:45:00"),Financial=Open(EsDailyStrategyCode.MorningBull)});Assert.Equal(EsDailyRouteKind.None,r.Kind);}
 [Fact] public void Wide_calendar_never_extends_evaluation_after_1545(){var r=EsDailyStrategyRouter.Route(Input("15:45:00") with{EffectiveFlatten=At("17:00:00"),Financial=Open(EsDailyStrategyCode.MorningBull)});Assert.Equal(EsDailyRouteKind.None,r.Kind);}
 [Fact] public void Value_date_is_event_date_not_wave_start()=>IsError(Input() with{TradingValueDate=new(2026,11,10)},"VALUE_DATE_MISMATCH");
 [Fact] public void Empty_source_identity_is_error()=>IsError(Input() with{SourceEventId=Guid.Empty},"EVENT_SESSION_UNAVAILABLE");
 [Fact] public void Calendar_missing_is_error()=>IsError(Input() with{SessionKnown=false},"EVENT_SESSION_UNAVAILABLE");
 [Fact] public void Invalid_session_interval_is_error()=>IsError(Input() with{EffectiveFlatten=At("09:00:00")},"EVENT_SESSION_UNAVAILABLE");
 [Theory][InlineData(EsDailyRouterFinancialState.EntryPending,0)][InlineData(EsDailyRouterFinancialState.EntryPending,1)][InlineData(EsDailyRouterFinancialState.ExitPending,1)][InlineData(EsDailyRouterFinancialState.ExitPending,0)]
 public void Pending_states_block_even_with_partial_fill_or_zero_quantity(EsDailyRouterFinancialState state,decimal qty)
 {
  var r=EsDailyStrategyRouter.Route(Input() with{Financial=Flat() with{State=state,SignedQuantity=qty,EsPendingOperationCount=1,PendingOperationId=Guid.NewGuid()},Bull=new(),Bear=new()});
  Assert.Equal(EsDailyRouteKind.BlockedNoTrade,r.Kind);Assert.Contains("No Trade",r.Description);Assert.Null(r.Strategy);
 }
 [Fact] public void Unresolved_other_contract_operation_blocks_current_entry(){var r=EsDailyStrategyRouter.Route(Input() with{Financial=Flat() with{EsPendingOperationCount=1,PositionContract="ES20260918"}});Assert.Equal(EsDailyRouteKind.BlockedNoTrade,r.Kind);}
 [Theory][InlineData(EsDailyRouterFinancialState.RecoveryPending)][InlineData(EsDailyRouterFinancialState.Unavailable)]
 public void Recovery_unavailable_is_error_never_flat(EsDailyRouterFinancialState state)=>IsError(Input() with{Financial=Flat() with{State=state}},"FINANCIAL_NOT_NORMAL");
 [Theory][InlineData(EsDailyStrategyCode.MorningBull,"11:00:00")][InlineData(EsDailyStrategyCode.MorningBear,"12:00:00")][InlineData(EsDailyStrategyCode.MorningBull,"13:30:00")][InlineData(EsDailyStrategyCode.MorningBear,"15:00:00")][InlineData(EsDailyStrategyCode.AfternoonBullFade,"15:00:00")][InlineData(EsDailyStrategyCode.AfternoonBearExtension,"15:44:59")]
 public void Existing_owner_continues_after_entry_horizon_without_enabling_new_entries(EsDailyStrategyCode owner,string time)
 {
  var r=EsDailyStrategyRouter.Route(Input(time) with{Financial=Open(owner),Enabled=EsDailyEnabledStrategies.None,Bull=Bull(),Bear=Bear()});
  Assert.Equal(EsDailyRouteKind.Selected,r.Kind);Assert.Equal(owner,r.Strategy);Assert.Equal(EsDailyRoutePurpose.ManageExisting,r.Purpose);
 }
 [Fact] public void Replacement_wave_is_none_not_ownership_transfer(){var input=Input("13:30:00") with{Financial=Open(EsDailyStrategyCode.MorningBull),Bull=Bull() with{WaveId="replacement",DcEma20=null}};var r=EsDailyStrategyRouter.Route(input);Assert.Equal("OWNER_LINEAGE_NONMATCH",r.Code);Assert.Equal(EsDailyStrategyCode.MorningBull,input.Financial!.PositionOwner);}
 [Fact] public void Missing_owner_policy_is_error()=>IsError(Input() with{Financial=Open(EsDailyStrategyCode.MorningBull) with{PositionPolicyVersion=null}},"POSITION_OWNER_INCONSISTENT");
 [Fact] public void Old_contract_exposure_blocks_current_entry_without_using_wrong_contract_data(){var r=EsDailyStrategyRouter.Route(Input() with{Contract="ES20270319",Financial=Open(EsDailyStrategyCode.MorningBull),Bull=new(),Bear=new()});Assert.Equal(EsDailyRouteKind.None,r.Kind);Assert.Equal("OWNER_CONTRACT_NONMATCH",r.Code);}
 [Fact] public void An_open_flag_without_position_is_error()=>IsError(Input() with{Financial=Flat() with{State=EsDailyRouterFinancialState.Open}},"FLAT_STATE_INCONSISTENT");
 [Fact] public void Flat_flag_with_exposure_is_error()=>IsError(Input() with{Financial=Flat() with{SignedQuantity=1,EsOpenPositionCount=1}},"POSITION_OWNER_INCONSISTENT");
 [Fact] public void Multiple_position_owners_is_error()=>IsError(Input() with{Financial=Open(EsDailyStrategyCode.MorningBull) with{EsOpenPositionCount=2}},"FINANCIAL_INCONSISTENT");
 [Fact] public void Fractional_futures_quantity_is_error()=>IsError(Input() with{Financial=Flat() with{SignedQuantity=0.5m}},"FINANCIAL_INCONSISTENT");
 [Fact] public void Different_run_cannot_supply_flatness()=>IsError(Input() with{Financial=Flat() with{Binding=Binding with{RuntimeId="other-run"}}},"FINANCIAL_BINDING_MISMATCH");
 [Fact] public void Different_owner_generation_cannot_supply_flatness()=>IsError(Input() with{Financial=Flat() with{Binding=Binding with{OwnerGeneration=Guid.NewGuid()}}},"FINANCIAL_BINDING_MISMATCH");
 [Fact] public void Different_broker_cannot_supply_flatness()=>IsError(Input() with{Financial=Flat() with{Binding=Binding with{Broker="other"}}},"FINANCIAL_BINDING_MISMATCH");
 [Fact] public void Missing_financial_revision_is_error()=>IsError(Input() with{Financial=Flat() with{Revision=0}},"FINANCIAL_BINDING_MISMATCH");
 [Fact] public void Invalid_enabled_bits_only_error_in_applicable_entry_horizon()=>IsError(Input() with{Enabled=(EsDailyEnabledStrategies)32},"CONFIGURATION_INVALID");
 [Fact] public void Summer_uses_Eastern_daylight_time()
 {
  var input=Input() with{GeneratedAt=DateTimeOffset.Parse("2026-07-09T13:30:00Z"),SessionOpen=DateTimeOffset.Parse("2026-07-09T13:30:00Z"),EffectiveFlatten=DateTimeOffset.Parse("2026-07-09T19:45:00Z"),TradingValueDate=new(2026,7,9),Financial=Flat() with{TradingValueDate=new(2026,7,9)}};
  Assert.Equal(EsDailyStrategyCode.MorningBull,EsDailyStrategyRouter.Route(input).Strategy);
 }
 [Fact] public void Every_minute_has_only_the_declared_entry_strategy()
 {
  for(var minute=0;minute<24*60;minute++)
  {
   var h=minute/60;var m=minute%60;var i=Input($"{h:D2}:{m:D2}:00");
   if(minute>=900)i=i with{Bull=Absent(),Bear=Bear()};
   var r=EsDailyStrategyRouter.Route(i);EsDailyStrategyCode? expected=minute>=570 && minute<660?EsDailyStrategyCode.MorningBull:minute>=810 && minute<900?EsDailyStrategyCode.AfternoonBullFade:minute>=900 && minute<945?EsDailyStrategyCode.AfternoonBearExtension:null;
   Assert.Equal(expected,r.Strategy);Assert.Equal(expected.HasValue?EsDailyRouteKind.Selected:EsDailyRouteKind.None,r.Kind);
  }
 }
 [Fact] public void Repeated_route_reads_preserve_publication_and_result(){var input=Input();var first=EsDailyStrategyRouter.Route(input);for(var i=0;i<100;i++)Assert.Equal(first,EsDailyStrategyRouter.Route(input));Assert.Equal(7,input.Financial!.Revision);}

 [Fact] public void Cache_never_defaults_missing_state_to_flat(){var c=new EsDailyRouterFinancialCache(Binding);Assert.Null(c.Read());}
 [Fact] public void Cache_orders_revisions_without_hashing()
 {
  var c=new EsDailyRouterFinancialCache(Binding);var f=Flat();Assert.Equal(EsDailyFinancialPublicationResult.Published,c.Publish(f));
  Assert.Equal(EsDailyFinancialPublicationResult.Duplicate,c.Publish(f with{}));Assert.Equal(EsDailyFinancialPublicationResult.Stale,c.Publish(f with{Revision=6}));Assert.Same(f,c.Read());
  Assert.Equal(EsDailyFinancialPublicationResult.ForeignBinding,c.Publish(f with{Binding=Binding with{OwnerGeneration=Guid.NewGuid()},Revision=99}));Assert.Same(f,c.Read());
 }
 [Fact] public void Same_revision_conflict_blocks_read_until_new_authoritative_publication()
 {
  var c=new EsDailyRouterFinancialCache(Binding);c.Publish(Flat());Assert.Equal(EsDailyFinancialPublicationResult.Conflict,c.Publish(Flat() with{SignedQuantity=1}));Assert.True(c.HasConflict);Assert.Null(c.Read());
  Assert.Equal(EsDailyFinancialPublicationResult.Published,c.Publish(Flat() with{Revision=8}));Assert.False(c.HasConflict);Assert.Equal(8,c.Read()!.Revision);
 }
 [Fact] public void Invalid_revision_cannot_replace_cache(){var c=new EsDailyRouterFinancialCache(Binding);Assert.Equal(EsDailyFinancialPublicationResult.Invalid,c.Publish(Flat() with{Revision=0}));Assert.Null(c.Read());}
 [Fact] public void Cache_cannot_mix_resident_run_callbacks(){var c=new EsDailyRouterFinancialCache(Binding);Assert.Equal(EsDailyFinancialPublicationResult.ForeignBinding,c.Publish(Flat() with{Binding=Binding with{RuntimeId="other-run"}}));Assert.Null(c.Read());}
 [Fact] public async Task Concurrent_publications_cannot_regress_current_revision()
 {
  var c=new EsDailyRouterFinancialCache(Binding);await Task.WhenAll(Enumerable.Range(1,100).Select(n=>Task.Run(()=>c.Publish(Flat() with{Revision=n}))));Assert.Equal(100,c.Read()!.Revision);Assert.False(c.HasConflict);
 }
 [Fact] public void Unknown_enablement_cannot_assume_a_matching_strategy_is_enabled()=>IsError(Input() with{UnknownEnabledStrategies=EsDailyEnabledStrategies.MorningBull},"CONFIGURATION_ENABLEMENT_UNAVAILABLE");
 [Fact] public void Unknown_competitor_enablement_cannot_silently_choose_other_matching_clock()=>IsError(Input() with{Bear=Bear(),UnknownEnabledStrategies=EsDailyEnabledStrategies.MorningBear},"CONFIGURATION_ENABLEMENT_UNAVAILABLE");
 [Fact] public void Unknown_enablement_of_known_nonmatching_wave_does_not_block_other_strategy(){var r=EsDailyStrategyRouter.Route(Input() with{UnknownEnabledStrategies=EsDailyEnabledStrategies.MorningBear});Assert.Equal(EsDailyStrategyCode.MorningBull,r.Strategy);}

 [Fact] public void Financial_wrong_value_date_is_error()=>IsError(Input() with{Financial=Flat() with{TradingValueDate=new(2026,11,6)}},"FINANCIAL_VALUE_DATE_MISMATCH");
 [Fact] public void Financial_missing_value_date_is_error()=>IsError(Input() with{Financial=Flat() with{TradingValueDate=null}},"FINANCIAL_VALUE_DATE_MISMATCH");

}
