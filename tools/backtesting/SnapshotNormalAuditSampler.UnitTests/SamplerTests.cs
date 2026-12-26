using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class SamplerTests
{
 static WorkerProcessIdentity Self=>WorkerV2Files.CurrentProcess();
 static CaseOwnedResourceObservationScope Scope(WorkerProcessIdentity pin,bool required=true)=>new(Guid.NewGuid(),1,[new(pin.ProcessId,pin.ProcessStartedUtcTicks,pin.ExecutablePath,pin.ExecutableSha256,required)],[],0);
 [Fact]public void ExactSelfAndRepeatedReadAuthenticated(){using var sampler=new NormalAuditOwnedProcessSampler();var pin=Self;var scope=Scope(pin);Assert.Equal(pin.ProcessId,Assert.Single(sampler.Read(scope,[])).Pid);Assert.True(Assert.Single(sampler.Read(scope,[pin])).RequiredAlive);}
 [Fact]public void AdditionalOwnerAuthenticated(){using var sampler=new NormalAuditOwnedProcessSampler();var pin=Self;var scope=Scope(pin)with{Processes=[]};Assert.Equal(pin.ProcessId,Assert.Single(sampler.Read(scope,[pin])).Pid);}
 [Fact]public void WrongStartRejected(){using var sampler=new NormalAuditOwnedProcessSampler();var pin=Self;Assert.Throws<SupervisionException>(()=>sampler.Read(Scope(pin with{ProcessStartedUtcTicks=pin.ProcessStartedUtcTicks-1}),[]));}
 [Fact]public void WrongImageRejected(){using var sampler=new NormalAuditOwnedProcessSampler();Assert.Throws<SupervisionException>(()=>sampler.Read(Scope(Self with{ExecutablePath=Path.Combine(Path.GetTempPath(),"wrong-image.exe")}),[]));}
 [Fact]public void WrongHashRejected(){using var sampler=new NormalAuditOwnedProcessSampler();Assert.Throws<SupervisionException>(()=>sampler.Read(Scope(Self with{ExecutableSha256=new('0',64)}),[]));}
 [Fact]public void PinnedHashCannotChangeAfterFirstRead(){using var sampler=new NormalAuditOwnedProcessSampler();var pin=Self;var scope=Scope(pin);sampler.Read(scope,[]);Assert.Throws<SupervisionException>(()=>sampler.Read(scope,[pin with{ExecutableSha256=new('0',64)}]));}
 [Fact]public void ScopeCannotChange(){using var sampler=new NormalAuditOwnedProcessSampler();var scope=Scope(Self);sampler.Read(scope,[]);Assert.Throws<SupervisionException>(()=>sampler.Read(scope with{Generation=2},[]));}
 [Fact]public void MissingRequiredProcessRejected(){using var sampler=new NormalAuditOwnedProcessSampler();Assert.Throws<SupervisionException>(()=>sampler.Read(Scope(Self with{ProcessId=int.MaxValue}),[]));}
 [Fact]public void ExitedOptionalProcessAbsent(){using var sampler=new NormalAuditOwnedProcessSampler();Assert.Empty(sampler.Read(Scope(Self with{ProcessId=int.MaxValue},false),[]));}
 [Fact]public void DisposedSamplerRejectsRead(){var sampler=new NormalAuditOwnedProcessSampler();sampler.Dispose();Assert.Throws<ObjectDisposedException>(()=>sampler.Read(Scope(Self),[]));}
 [Fact]public void OversizedRosterRejected(){using var sampler=new NormalAuditOwnedProcessSampler();Assert.Throws<SupervisionException>(()=>sampler.Read(Scope(Self),Enumerable.Repeat(Self,65).ToArray()));}
 [Theory][InlineData(0)][InlineData(5001)]public void ScanBudgetRemainsBounded(int milliseconds)=>Assert.Throws<ArgumentOutOfRangeException>(()=>new NormalAuditOwnedProcessSampler(TimeSpan.FromMilliseconds(milliseconds)));
}