using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotControllerProbe;
using Ifm.SnapshotOpeningVerifier;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotOpeningVerifier.UnitTests;
public sealed class FinancialVerificationTests
{
 static readonly string Hash=new('a',64);
 static OpeningVerificationInput Input()
 {
  var c=JsonSerializer.Deserialize<EsDailySnapshotCase>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"case.json")),EsDailySnapshotJson.CreateOptions())!;
  var b=new PrivateSnapshotObservationResult(1,c.CaseId,"Partial","db","owner","marker",true,"RepeatableRead",true,false,false,true,false,false,Hash,Hash,Hash,4,0,0,[],[],[],[],Hash);
  var e=new CaseNonFinancialEffectProof(1,Guid.NewGuid(),1,Hash,Hash,Hash,false,false,0,0,Hash,Hash);
  return new(c,b,b,e,new(){["Generation"]=1L},new(),new(),new(){["Generation"]=1L},new(){["Generation"]=1L},[],new());
 }
 [Fact] public void EmptyInternallyNamedEvidenceNeverAcceptsOpening()=>Assert.False(OpeningVerifier.Verify(Input()).OpeningDecisionAccepted);
 [Theory][InlineData("credential")][InlineData("adapter")][InlineData("attempt")][InlineData("mutation")]
 public void FinancialEffectDimensionsRejectEvenIfBeforeAfterHashMatches(string fault)
 {
  var input=Input();var e=input.Effect;e=fault switch{"credential"=>e with{ExecutableFinancialCredentialsBound=true},"adapter"=>e with{FinancialAdapterBound=true},"attempt"=>e with{FinancialEffectAttempts=1},_=>e with{FinancialMutationsObserved=1}};
  var result=OpeningVerifier.Verify(input with{Effect=e});Assert.False(result.OpeningDecisionAccepted);Assert.Contains("FINANCIAL.EFFECT_PROOF",result.Failures);
 }
 [Theory][InlineData("unknown")][InlineData("mutation")][InlineData("changedFingerprint")][InlineData("partialBaseline")]
 public void IndependentFinancialScopeCannotBeInferredFromGreenAudit(string fault)
 {
  var input=Input();var a=input.Actual;var b=input.Baseline;if(fault=="partialBaseline")b=b with{ObservedAllTables=false};else a=fault switch{"unknown"=>a with{HasUnclassifiedRows=true},"mutation"=>a with{HasFinancialEffects=true},_=>a with{FinancialStateSha256=new string('b',64)}};
  Assert.Contains("FINANCIAL.INDEPENDENT_BEFORE_AFTER",OpeningVerifier.Verify(input with{Actual=a,Baseline=b}).Failures);
 }
 [Fact] public void MalformedPreparedBytesCannotMasqueradeAsSubmittedOrLifecycleProof()
 {
  var result=OpeningVerifier.Verify(Input() with{PreparedEnvelope=[1,2,3]});Assert.Contains(result.Failures,f=>f.StartsWith("COLLECTOR.OR_ORACLE_INVALID"));Assert.Equal("NotExecuted_NotQualified",result.FinancialLifecycle);Assert.Equal("NotApplicable_ToOpeningDecisionProfile",result.FillAndClosePnl);
 }
}
