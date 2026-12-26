using System.Text.Json;
using Ifm.SnapshotNativeJournalOwner;
namespace NativeJournalOwnerTests;
public sealed class SourceSequenceTests
{
 [Theory][InlineData("public.entity_type_id_entitytypeid_seq")][InlineData("public.event_name_id_eventnameid_seq")][InlineData("public.event_log_eventversion_seq")]
 public void Actual_source_sequences_are_bounded_and_declared(string name){Assert.True(NativeJournalPostgresObservation.IsSourceSequence(new(name,1,1,5,true)));Assert.False(NativeJournalPostgresObservation.IsSourceSequence(new(name,1,1,65537,true)));}
 [Fact]public void Unused_original_input_journal_sequence_is_not_a_source_replay(){const string n="public.futures_iti_input_journal_input_id_seq";Assert.True(NativeJournalPostgresObservation.IsSourceSequence(new(n,1,1,1,false)));Assert.False(NativeJournalPostgresObservation.IsSourceSequence(new(n,1,1,1,true)));Assert.False(NativeJournalPostgresObservation.IsSourceSequence(new(n,1,1,2,false)));}
 [Fact]public void Unknown_financial_identity_sequence_cannot_be_hidden_by_empty_tables(){Assert.False(NativeJournalPostgresObservation.IsSourceSequence(new("public.financial_order_id_seq",1,1,1,false)));}
 [Fact]public void New_empty_foreign_schema_is_not_declared_source_schema(){Assert.False(NativeJournalDeclaredSchema.ContainsTable("trade.order"));Assert.False(NativeJournalDeclaredSchema.ContainsTable("public.unknown"));Assert.True(NativeJournalDeclaredSchema.ContainsTable("public.event_log"));Assert.True(NativeJournalDeclaredSchema.ContainsTable("securities.futures_contract"));}
}
