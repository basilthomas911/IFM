using Ifm.SnapshotFinancialNormalRoot;
public sealed class FinancialBrokerStartupDiagnosticTests
{
 [Fact] public void First_and_final_actual_failures_are_retained_with_bounded_distinct_detail()
 {
  var diagnostic=new FinancialBrokerObservationStartupDiagnostics();Assert.False(diagnostic.Observe(null));Assert.True(diagnostic.Observe("Original missing account receipt"));Assert.False(diagnostic.Observe("Original missing account receipt"));
  for(var i=0;i<20;i++)diagnostic.Observe(i+new string('x',2000));
  var final=diagnostic.Capture(false,0);Assert.Equal("Original missing account receipt",final.FirstFailure);Assert.Equal(8,final.DistinctFailures.Length);Assert.All(final.DistinctFailures,s=>Assert.True(s.Length<=1024));Assert.True(final.AdditionalFailureTransitions>0);Assert.False(final.AccountHealthy);Assert.Equal(0,final.ConfirmedSnapshots);Assert.Equal(1024,final.LastFailure!.Length);
 }
}

