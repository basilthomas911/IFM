using Ifm.SnapshotFinancialRamRecoveryHost;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public class RamRecoveryBindingTests
{
 static EsDailyRamSourceIdentity Source(Guid run)=>new(EsDailyRamSourceKind.PreparedHistorical,run,Guid.NewGuid(),new(run,new(2026,12,4),"ES20261218","prepared-original"));
 [Fact] public void AcceptsActualPreparedSourceWithoutNativeIdentity(){var run=Guid.NewGuid();RamRetainedFinancialRecoveryBinding.RequirePreparedSource(Source(run),run,"ES20261218");}
 [Fact] public void RefusesLiveSource(){var run=Guid.NewGuid();Assert.Throws<InvalidDataException>(()=>RamRetainedFinancialRecoveryBinding.RequirePreparedSource(Source(run) with{Kind=EsDailyRamSourceKind.LiveNative},run,"ES20261218"));}
 [Fact] public void RefusesDifferentRun(){var run=Guid.NewGuid();Assert.Throws<InvalidDataException>(()=>RamRetainedFinancialRecoveryBinding.RequirePreparedSource(Source(run),Guid.NewGuid(),"ES20261218"));}
 [Fact] public void RefusesDifferentContract(){var run=Guid.NewGuid();Assert.Throws<InvalidDataException>(()=>RamRetainedFinancialRecoveryBinding.RequirePreparedSource(Source(run),run,"ES20270319"));}
 [Fact] public void RefusesMissingEpoch(){var run=Guid.NewGuid();Assert.Throws<InvalidDataException>(()=>RamRetainedFinancialRecoveryBinding.RequirePreparedSource(Source(run) with{SourceEpoch=Guid.Empty},run,"ES20261218"));}
 static WorkerProcessIdentity Original()=>new(17,100,"C:/isolated/original.exe",new string('a',64));
 [Fact] public void RequiresAllOriginalSubmitters(){var run=Guid.NewGuid();var first=Original();var second=first with{ProcessId=18};var proof=new RamOriginalSubmitterExclusion("RAM.OriginalSubmittersExcluded.v1",run,true,[first]);Assert.Throws<InvalidDataException>(()=>RamRetainedFinancialRecoveryBinding.RequireExclusionDeclaration(proof,run,[first,second]));}
 [Fact] public void RefusesIncompleteExclusion(){var run=Guid.NewGuid();var original=Original();var proof=new RamOriginalSubmitterExclusion("RAM.OriginalSubmittersExcluded.v1",run,false,[original]);Assert.Throws<InvalidDataException>(()=>RamRetainedFinancialRecoveryBinding.RequireExclusionDeclaration(proof,run,[original]));}
 [Fact] public void RefusesEmptyOriginalSet(){var run=Guid.NewGuid();Assert.Throws<InvalidDataException>(()=>RamRetainedFinancialRecoveryBinding.RequireExclusionDeclaration(new("RAM.OriginalSubmittersExcluded.v1",run,true,[]),run,[]));}
 [Fact] public void AcceptsExactExclusionDeclaration(){var run=Guid.NewGuid();var original=Original();RamRetainedFinancialRecoveryBinding.RequireExclusionDeclaration(new("RAM.OriginalSubmittersExcluded.v1",run,true,[original]),run,[original]);}
 [Fact] public void RecoveryOwnerHasNoSubmissionEntryPoint(){var methods=typeof(RamRetainedFinancialExecutionOwner).GetMethods();Assert.DoesNotContain(methods,m=>m.Name.StartsWith("Submit",StringComparison.Ordinal)||m.Name=="RequestMatchedCloseAsync");}
}
