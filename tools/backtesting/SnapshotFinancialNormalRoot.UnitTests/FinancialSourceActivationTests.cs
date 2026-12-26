using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
public sealed class FinancialSourceActivationTests
{
 static (FinancialOwnedSubject Subject,NativeJournalBinding Binding,ActivateEsDailySessionCommand Command) Input()
 {
  var run=Guid.NewGuid();var clock=Guid.NewGuid();var journal=Guid.NewGuid();var session=new EsDailySessionEntityId(run,new DateOnly(2026,11,4),"ES20261218","RawWithInitialBarCalibration.v1");var subject=new FinancialOwnedSubject(run,7,clock,journal,session.CommandStream,"1","2","ControlledAccount",session.Contract);var b=new NativeJournalBinding(run,7,clock,Guid.NewGuid(),session,journal,1,10252,1,0,0,1710,1);var command=new ActivateEsDailySessionCommand{CommandId=Guid.NewGuid(),EntityId=session,Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ActivateEsDailySessionCommand.Verb,session.Format()),Activation=new(){SourceEpoch=journal,CaptureOnly=true,History=new(session.HistoryId,0,[],[]),RthOpenUtc=new(2026,11,4,14,30,0,DateTimeKind.Utc),FlattenUtc=new(2026,11,4,20,55,0,DateTimeKind.Utc),CalendarVersion="ES.Daily.ExchangeCalendar.v1",SourceResolution="RawTrades.v1"}};return(subject,b,command);
 }
 [Fact]public void Exact_fresh_capture_only_recipe_is_only_input_scope_proof_not_native_or_financial_ready(){var(s,b,c)=Input();FinancialSourceActivationGuard.Require(s,b,c,s.Contract);Assert.NotEqual(b.NativeTradeEpoch,b.WorkerGeneration);}
 [Theory][InlineData("run")][InlineData("clock")][InlineData("journal")][InlineData("native")][InlineData("alreadyApplied")][InlineData("scope")][InlineData("entry")][InlineData("activationEpoch")][InlineData("definition")][InlineData("bareEntity")]
 public void Foreign_or_entry_enabled_source_recipe_rejects_before_any_effect(string fault)
 {
  var(s,b,c)=Input();var definition=s.Contract;if(fault=="run")b=b with{RunId=Guid.NewGuid()};if(fault=="clock")b=b with{WorkerGeneration=Guid.NewGuid()};if(fault=="journal")b=b with{JournalEpoch=Guid.NewGuid()};if(fault=="native")b=b with{NativeTradeEpoch=Guid.Empty};if(fault=="alreadyApplied")b=b with{InitialRawOrdinal=1};if(fault=="scope")c=c with{Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ActivateEsDailySessionCommand.Verb,"foreign")};if(fault=="entry")c=c with{Activation=c.Activation with{CaptureOnly=false}};if(fault=="activationEpoch")c=c with{Activation=c.Activation with{SourceEpoch=Guid.NewGuid()}};if(fault=="definition")definition="ES20270319";if(fault=="bareEntity")s=s with{SourceSessionId=b.Session.Format()};Assert.Throws<InvalidDataException>(()=>FinancialSourceActivationGuard.Require(s,b,c,definition));
 }
}

