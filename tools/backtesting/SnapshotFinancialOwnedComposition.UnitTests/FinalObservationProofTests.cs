using Ifm.SnapshotFinancialOwnedComposition;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialReadback;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class FinalObservationProofTests
{
 static (FinancialOwnedSubject Subject,FinancialNativeDrainBoundary Boundary,FinancialActualReconciliationReadback Readback) Controlled()
 {
  var s=new FinancialOwnedSubject(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),"session","portfolio","fund","account","ES20261218");var c=new WorkerV2FinalCut(DateTimeOffset.UnixEpoch.AddTicks(12),1407,"raw",1407,1405,"ActualFinancialDrainObservation",[new("raw",1407)]);var b=new FinancialNativeDrainBoundary("FinancialNativeDrainBoundary.v1",new(s,c,new("controlled-seal",1,new('a',64))),c,1200,s.ClockGeneration,Guid.NewGuid(),s.SourceJournalEpoch,s.SourceSessionId,s.Contract,1407,1405,Guid.NewGuid());var r=new FinancialActualReconciliationReadback(s,c,new(0,true,[],0,true,1,1,2,2,10),new("controlled-readback",1,new('b',64))){ActualDrainBoundary=b};return(s,b,r);
 }
 [Fact]public void Pure_guard_accepts_consistent_flat_joined_receipt_without_conferring_readiness(){var x=Controlled();ActualFinancialFinalObservation.RequireActualFlat(x.Subject,x.Readback,x.Boundary,true);}
 [Theory][InlineData("unknown")][InlineData("nonflat")][InlineData("pending")][InlineData("unconfirmed")][InlineData("writers")][InlineData("foreignSubject")][InlineData("foreignNative")][InlineData("foreignSourceFrame")][InlineData("replacedSeal")]
 public void Uncertain_or_foreign_observation_cannot_be_returned_as_reconciled(string kind)
 {var x=Controlled();var r=x.Readback;var assessment=r.Assessment;r=kind switch{
 "unknown"=>r with{Assessment=assessment with{RemainingPosition=null}},"nonflat"=>r with{Assessment=assessment with{RemainingPosition=1}},"pending"=>r with{Assessment=assessment with{PendingObligations=["unsettled"]}},"unconfirmed"=>r with{Assessment=assessment with{UnconfirmedBrokerWrites=1}},"writers"=>r with{Assessment=assessment with{FinancialWritersJoined=false}},"foreignSubject"=>r with{Subject=x.Subject with{RunId=Guid.NewGuid()}},"foreignNative"=>r with{ActualDrainBoundary=x.Boundary with{NativeTradeEpoch=Guid.NewGuid()}},"foreignSourceFrame"=>r with{ActualDrainBoundary=x.Boundary with{LastActualSourceCausalFrameId=Guid.NewGuid()}},_=>r with{ActualDrainBoundary=x.Boundary with{EntrySeal=x.Boundary.EntrySeal with{ActualSealReceipt=new("replaced",1,new('c',64))}}}};Assert.Throws<InvalidDataException>(()=>ActualFinancialFinalObservation.RequireActualFlat(x.Subject,r,x.Boundary,true));}
}
