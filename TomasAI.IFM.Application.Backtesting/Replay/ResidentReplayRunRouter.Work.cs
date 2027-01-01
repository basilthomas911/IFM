using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Replay;

public sealed partial class ResidentReplayRunRouter
{
    public IReplayPublicationWork? PreparePublication(MessageOrigin? origin, ActorSubject source, string wireSha256)
    {
        var context = Resolve(origin); using var scope = EnterRun(context);
        var work = context.Work.PreparePublication(origin, source, wireSha256);
        return work is null ? null : new RoutedPublication(this, context, work);
    }

    public IReplayArrivalWork? AdmitPublication(MessageOrigin? origin, ActorSubject source, string wireSha256,
        IReadOnlyList<ActorSubject> destinations)
    {
        var context = Resolve(origin); using var scope = EnterRun(context);
        var work = context.Work.AdmitPublication(origin, source, wireSha256, destinations);
        return work is null ? null : new RoutedArrival(this, context, work);
    }

    public IReplayStagedEffect? PrepareEffect(MessageOrigin? origin, string effectId, string payloadSha256)
    {
        var context = Resolve(origin); using var scope = EnterRun(context);
        var effect = context.Work.PrepareEffect(origin, effectId, payloadSha256);
        return effect is null ? null : new RoutedEffect(this, context, effect);
    }

    public IReplayStagedEffect? ClaimCommittedEffect(MessageOrigin? origin, string effectId, string payloadSha256)
    {
        var context = Resolve(origin); using var scope = EnterRun(context);
        var effect = context.Work.ClaimCommittedEffect(origin, effectId, payloadSha256);
        return effect is null ? null : new RoutedEffect(this, context, effect);
    }

    public IReplayDeferredWork? RegisterDeferredWork(MessageOrigin? origin, string owner)
    {
        var context = Resolve(origin); using var scope = EnterRun(context);
        var work = context.Work.RegisterDeferredWork(origin, owner);
        return work is null ? null : new RoutedDeferred(this, context, work);
    }

    sealed class RoutedPublication(ResidentReplayRunRouter router, ResidentReplayRunContext context, IReplayPublicationWork work) : IReplayPublicationWork
    {
        public void ConfirmPublished() { using var scope = router.EnterRun(context); work.ConfirmPublished(); }
    }

    sealed class RoutedArrival(ResidentReplayRunRouter router, ResidentReplayRunContext context, IReplayArrivalWork work) : IReplayArrivalWork
    {
        public void ConfirmAdmitted() { using var scope = router.EnterRun(context); work.ConfirmAdmitted(); }
    }

    sealed class RoutedEffect(ResidentReplayRunRouter router, ResidentReplayRunContext context, IReplayStagedEffect effect) : IReplayStagedEffect
    {
        public void ConfirmCommitted() { using var scope = router.EnterRun(context); effect.ConfirmCommitted(); }
        public void ConfirmRolledBack() { using var scope = router.EnterRun(context); effect.ConfirmRolledBack(); }
        public IDisposable EnterDispatchContext() => router.EnterOwned(context, effect.EnterDispatchContext);
        public void ConfirmDispatched() { using var scope = router.EnterRun(context); effect.ConfirmDispatched(); }
    }

    sealed class RoutedDeferred(ResidentReplayRunRouter router, ResidentReplayRunContext context, IReplayDeferredWork work) : IReplayDeferredWork
    {
        public void ConfirmAdmitted() { using var scope = router.EnterRun(context); work.ConfirmAdmitted(); }
        public void RejectBeforeAdmission() { using var scope = router.EnterRun(context); work.RejectBeforeAdmission(); }
        public IDisposable EnterProcessingContext() => router.EnterOwned(context, work.EnterProcessingContext);
        public void ConfirmCompleted() { using var scope = router.EnterRun(context); work.ConfirmCompleted(); }
        public void ReportFailure(Exception error) { using var scope = router.EnterRun(context); work.ReportFailure(error); }
    }
}
