using Ifm.SnapshotNativeJournalOwner;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using System.Text.Json;
namespace NativeJournalOwnerTests;
public sealed class SourceObservationTests
{
 static readonly Guid Run=Guid.NewGuid(),Native=Guid.NewGuid(),Journal=Guid.NewGuid();static readonly EsDailySessionEntityId Session=new(Run,new(2026,11,4),"ES20261218","RawWithInitialBarCalibration.v1");
 static EsDailySessionStateSnapshottedEvent State()=>new(){Id=Guid.NewGuid(),EntityId=Session,Definition=new(){Id=Session,Revision=1,Activation=new(){CaptureOnly=true,SourceEpoch=Journal}},NewDecisionIds=[]};
 static void Verify(EsDailySessionStateSnapshottedEvent value)=>NativeJournalPostgresObservation.ValidateSourceEvent(1,1,value.GetType().FullName!,EventLogMessagePackCodec.Shared.Serialize(value),Session,Journal,Native);
 [Fact]public void Actual_source_codec_accepts_capture_only_state_with_no_financial_authority(){Verify(State());}
 [Theory][InlineData("Account")][InlineData("Portfolio")][InlineData("Fund")][InlineData("Assignment")][InlineData("CaptureOnly")][InlineData("Capacity")][InlineData("NewDecision")]
 public void Every_source_snapshot_is_rejected_when_it_carries_financial_authority_or_decision(string changed)
 {
  var e=State();e=changed switch{"Account"=>e with{Definition=e.Definition with{Activation=e.Definition.Activation with{AccountAlias="paper"}}},"Portfolio"=>e with{Definition=e.Definition with{Activation=e.Definition.Activation with{PortfolioId=1}}},"Fund"=>e with{Definition=e.Definition with{Activation=e.Definition.Activation with{FundId=1}}},"Assignment"=>e with{Definition=e.Definition with{Activation=e.Definition.Activation with{AssignmentId=Guid.NewGuid()}}},"CaptureOnly"=>e with{Definition=e.Definition with{Activation=e.Definition.Activation with{CaptureOnly=false}}},"Capacity"=>e with{Definition=e.Definition with{CapacityDecisionId=Guid.NewGuid()}},_=>e with{NewDecisionIds=[Guid.NewGuid()]}};
  Assert.Throws<InvalidDataException>(()=>Verify(e));
 }
 [Fact]public void Unrecognized_mixed_event_type_cannot_be_financial_absence(){var e=State();Assert.Throws<InvalidDataException>(()=>NativeJournalPostgresObservation.ValidateSourceEvent(1,1,"Unknown.FinancialFill",EventLogMessagePackCodec.Shared.Serialize(e),Session,Journal,Native));}
 [Fact]public void Foreign_native_frame_is_rejected_after_actual_codec_decode(){var e=new EsDailyFramesObservedEvent{Id=Guid.NewGuid(),EntityId=Session,SourceEpoch=Journal,NativeCursor=new("GLBX.MDP3",1,10252,Native,1,1,[Guid.NewGuid()]){EntryAllowed=false,IndicatorsUnavailable=true},Frames=[new(1,1,6000,1,false,1,false,-1){OriginalNativeEpoch=Guid.NewGuid(),OriginalNativeOrdinal=1,OriginalNativeObservationId=Guid.NewGuid()}]};Assert.Throws<InvalidDataException>(()=>NativeJournalPostgresObservation.ValidateSourceEvent(1,1,e.GetType().FullName!,EventLogMessagePackCodec.Shared.Serialize(e),Session,Journal,Native));}
 [Theory][InlineData("trade.order")][InlineData("public.unknown")][InlineData("public.futures_iti_input_journal")]
 public void Unknown_or_financial_nonempty_table_is_never_ignored(string table){using var row=JsonDocument.Parse("{}");Assert.False(NativeJournalPostgresObservation.IsSourceMetadataRow(table,row.RootElement,Session));}
 [Fact]public void Exact_source_stream_required_for_metadata(){using var row=JsonDocument.Parse(JsonSerializer.Serialize(new{eventstream=Session.CommandStream}));Assert.True(NativeJournalPostgresObservation.IsSourceMetadataRow("public.event_stream_id",row.RootElement,Session));using var foreign=JsonDocument.Parse("{\"eventstream\":\"Command.PortfolioExecution.other\"}");Assert.False(NativeJournalPostgresObservation.IsSourceMetadataRow("public.event_stream_id",foreign.RootElement,Session));}
}

