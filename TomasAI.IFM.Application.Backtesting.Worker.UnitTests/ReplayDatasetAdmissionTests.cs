using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.MarketData;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayDatasetAdmissionTests
{
    [Fact]
    public async Task Actual_replay_epoch_is_admitted_while_foreign_and_closed_sources_remain_fenced()
    {
        var registry = new DatasetWorkerAdmissionRegistry();
        var date = new DateOnly(2026, 11, 4);
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        registry.Admit(new("GLBX.MDP3", date, Guid.NewGuid(), Guid.NewGuid(), 1));
        var route = new ActorSubject(ActorType.Realtime, "FuturesVwapSignal", "Updated", "1:20261104:ES20261218");
        Assert.False(registry.TryEnter(route, "GLBX.MDP3", clock.WorkerGenerationId, out _));
        var admission = new ReplayDatasetAdmission(registry, clock, date, 1);
        admission.Admit(); admission.Admit();
        Assert.True(registry.TryEnter(route, "GLBX.MDP3", clock.WorkerGenerationId, out var active));
        Assert.False(registry.TryEnter(route, "GLBX.MDP3", Guid.NewGuid(), out _));
        Assert.False(registry.TryEnter(route, "OTHER", clock.WorkerGenerationId, out _));
        var draining = admission.DisposeAsync().AsTask();
        Assert.False(draining.IsCompleted);
        Assert.False(registry.TryEnter(route, "GLBX.MDP3", clock.WorkerGenerationId, out _));
        active!.Dispose(); await draining.WaitAsync(TimeSpan.FromSeconds(2));
        await admission.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => admission.Admit());
    }
    [Fact]
    public async Task Owner_callback_observes_committed_exact_source_identity_and_failure_retires_it()
    {
        var clock=new ReplayTimeProvider(new(2026,11,4,14,30,0,TimeSpan.Zero),new(Guid.NewGuid(),1));
        var registry=new DatasetWorkerAdmissionRegistry();var date=new DateOnly(2026,11,4);var seen=0;
        await using var owner=new ReplayDatasetAdmission(registry,clock,date,17,(actual,identity)=>
        {
            Assert.Same(registry,actual);Assert.True(actual.TryGet("GLBX.MDP3",out var current));Assert.Equal(identity,current);
            Assert.Equal(clock.Identity.RunId,identity.WorkerInstanceId);Assert.Equal(clock.WorkerGenerationId,identity.GenerationId);
            Assert.Equal(date,identity.ValueDate);Assert.Equal(17,identity.ManifestRevision);seen++;
        });
        owner.Admit();owner.Admit();Assert.Equal(2,seen);
        await owner.DisposeAsync();Assert.False(registry.TryGet("GLBX.MDP3",out _));
        await using var failed=new ReplayDatasetAdmission(registry,clock,date,18,(_,_)=>throw new InvalidOperationException("controlled bind failure"));
        Assert.Throws<InvalidOperationException>(()=>failed.Admit());Assert.False(registry.TryGet("GLBX.MDP3",out _));
    }

}
