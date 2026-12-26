using System.Collections.Immutable;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotNativeJournalOwner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace NativeJournalOwnerTests;
public sealed class FinalCutTests
{
 static (SourceJournalDatabaseObservation,ImmutableArray<NativeAcknowledgedJournalFrame>) Fixture()
 {
  var session=new EsDailySessionEntityId(Guid.NewGuid(),new(2026,11,4),"ES20261218","RawWithInitialBarCalibration.v1");var epoch=Guid.NewGuid();var journal=Guid.NewGuid();var id=Guid.NewGuid();var observation=Guid.NewGuid();
  var frame=new EsDailyExitSourceFrame(1,42,6000.25m,2,false,1,false,-1){OriginalNativeEpoch=epoch,OriginalNativeOrdinal=7,OriginalNativeObservationId=observation};
  var committed=new EsDailyCommittedExitFrame(session,journal,frame,id,2);var association=new OriginalNativeJournalAssociation(Guid.NewGuid(),new('a',64),epoch,7,42,committed);
  var e=new SourceJournalEventObservation(500,2,id,typeof(EsDailyFramesObservedEvent).FullName!,new('b',64),1){NativeFrames=[new(1,42,6000.25m,2,epoch,7,observation)]};
  return(new("private","principal",true,false,false,new('c',64),[],[e],[]),[new(9,11,3,42,43,44,new('d',64),[],[association],Guid.NewGuid())]);
 }
 [Fact]public void SQL_original_frame_must_match_actual_committed_receipt_while_raw_native_and_journal_ordinals_differ(){var(o,a)=Fixture();Assert.True(NativeJournalFinalCut.Matches(o,a));Assert.NotEqual((long)a[0].OriginalRawOrdinal,a[0].OriginalAssociations[0].NativeOrdinal);Assert.NotEqual(a[0].OriginalAssociations[0].NativeOrdinal,a[0].OriginalAssociations[0].Committed.Frame.Ordinal);}
 [Theory][InlineData("EventId")][InlineData("Revision")][InlineData("NativeOrdinal")][InlineData("Price")][InlineData("ObservationId")]
 public void Equal_count_but_wrong_SQL_original_is_rejected(string part){var(o,a)=Fixture();var e=o.Events[0];var f=e.NativeFrames[0];e=part switch{"EventId"=>e with{Id=Guid.NewGuid()},"Revision"=>e with{StreamVersion=3},_=>e with{NativeFrames=[part switch{"NativeOrdinal"=>f with{NativeOrdinal=11},"Price"=>f with{Price=6000.50m},_=>f with{OriginalObservationId=Guid.NewGuid()}}]}};Assert.False(NativeJournalFinalCut.Matches(o with{Events=[e]},a));}
 [Fact]public void Duplicate_commit_cannot_stand_in_for_missing_frame(){var(o,a)=Fixture();Assert.False(NativeJournalFinalCut.Matches(o,[a[0] with{OriginalAssociations=[a[0].OriginalAssociations[0],a[0].OriginalAssociations[0]]}]));}
 [Fact]public void Unknown_SQL_dimension_blocks_even_matching_source_receipt(){var(o,a)=Fixture();Assert.False(NativeJournalFinalCut.Matches(o with{HasUnclassifiedRows=true},a));}
}
