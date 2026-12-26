using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.EventProjector;

namespace Ifm.SnapshotNormalQualification;

public sealed record NormalAuditOwnedAdmission(CaseBackendResourceSelection Selection,
    CaseResourceBackendReceipt Provisioning, WorkerPinnedFile ProfileManifest, WorkerPinnedFile ConsumedPackage,
    ImmutableArray<string> AllowedAuditStreams, int MaximumEvents, int MaximumPolls, int PollMilliseconds,NormalAuditOperationDiagnostics? Diagnostics=null,bool FirstSourceDiagnostic=false);
public sealed record NormalAuditSourceEvidence(Guid EventId, string Stream, long CommittedRevision,
    string PayloadSha256, bool CaughtUp, bool? QueueAdmission, long CommitNanoseconds, long ProjectionReadbackNanoseconds);
public sealed record NormalAuditOwningEvidence(ImmutableArray<NormalAuditSourceEvidence> Sources,
    bool ProjectorStarted, bool ProjectorStopped, long DeniedPortfolioReads, string Scope,
    Ifm.SnapshotControllerProbe.PrivateSnapshotObservationResult? Baseline,
    Ifm.SnapshotControllerProbe.PrivateSnapshotObservationResult? Final);

/// <summary>
/// Actual normal projector lifecycle, not an alternative in-process descriptor applier. Root must
/// first admit a new component package and provision W04-owned PG/NATS. No launch entry point exists.
/// </summary>
public sealed class NormalAuditOwningDriver
{
    public static void ValidateRecipe(SnapshotRuntimeProfileBinding binding, NormalAuditOwnedAdmission admission)
    {
        if (binding.Manifest.ProfileId != "NormalAuditComponent.v1"
            || binding.Manifest.Recipe is not { RequiresPostgres: true, RequiresNats: true, RequiresNativeMarketData: false, BrokerRoute: "NonExecuting" }
            || binding.Capability.AllowFinancialCommit || binding.Manifest.Sdk is null
            || !admission.Selection.RequiresNats || admission.Selection.ProfileId != binding.Manifest.ProfileId
            || admission.Selection.ProfileManifestSha256 != binding.ManifestSha256)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.EXPLICIT_OWNED_NONFINANCIAL_RECIPE_REQUIRED");
        if (admission.MaximumEvents is < 1 or > 32 || admission.MaximumPolls is < 1 or > 256
            || admission.PollMilliseconds is < 1 or > 250 || admission.AllowedAuditStreams.IsDefaultOrEmpty
            || admission.AllowedAuditStreams.Length > 32 || admission.AllowedAuditStreams.Distinct(StringComparer.Ordinal).Count() != admission.AllowedAuditStreams.Length
            || admission.AllowedAuditStreams.Any(s => !s.StartsWith(EsDailyAuditEventFactory.StreamPrefix, StringComparison.Ordinal)))
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.FINITE_AUDIT_SCOPE_REQUIRED");
    }

    internal async Task<NormalAuditOwningEvidence> RunAsync(NormalSnapshotFacade facade,
        Func<NormalAuditBoundServices> resolve, Func<CancellationToken,Task> prepareSchemas,
        Func<CancellationToken,Task<Ifm.SnapshotControllerProbe.PrivateSnapshotObservationResult>> observe,
        SnapshotRuntimeProfileBinding binding, AttemptSupervisor owner,
        SnapshotBoundPostgres verifiedPostgres, NormalAuditOwnedAdmission admission,
        ImmutableArray<EsDailyAuditEvent> sources, ImmutableArray<NormalAuditEncodedSource> originalSources,
        EsDailyCanonicalLimits limits, NormalAuditComponentControl control, CancellationToken token)
    {
        ValidateRecipe(binding, admission);
        owner.RequireAdmission();
        WorkerV2Files.Verify(admission.ProfileManifest);
        WorkerV2Files.Verify(admission.ConsumedPackage);
        if (admission.ProfileManifest.Sha256 != binding.ManifestSha256)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.PROFILE_PIN_MISMATCH");
        var component = NormalAuditComponentProfile.Read(admission.ProfileManifest);
        byte[] Canonical(object value) => EsDailyCanonical.Encode(EsDailyCanonical.FromJson(System.Text.Json.JsonSerializer.SerializeToElement(value)), limits);
        if (!Canonical(component.Binding.Manifest).SequenceEqual(Canonical(binding.Manifest))
            || admission.MaximumEvents != component.Manifest.MaximumEvents
            || admission.MaximumPolls != component.Manifest.MaximumPolls
            || admission.PollMilliseconds != component.Manifest.PollMilliseconds)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.PROFILE_CONTENT_MISMATCH");
        using var package = new SnapshotConsumedPackage(admission.ConsumedPackage, NormalAuditComponentProfile.ProfileId);
        foreach (var assembly in new[] { typeof(IntrinsicTimeStrategyWorkflowEventProjector).Assembly,
            typeof(TomasAI.IFM.Application.Api.Server.Core.DependencyInjection.CoreServiceRegistration).Assembly,
            typeof(EsDailySnapshotAuditAppender).Assembly, typeof(EsDailySnapshotAuditProjectionDescriptors).Assembly,
            typeof(SnapshotConsumedPackage).Assembly, typeof(AttemptSupervisor).Assembly,
            typeof(CaseResourceBackendReceipt).Assembly, typeof(NormalAuditOwningDriver).Assembly }.Distinct())
            package.RequireLoadedOwner(assembly);
        var claim = admission.Provisioning.Claim;
        if (owner.Identity.RunId != claim.RunId || owner.Identity.Generation != claim.Generation
            || owner.Identity.SubmittedRequestSha256 != claim.SubmittedRequestSha256
            || verifiedPostgres.RunId != claim.RunId || verifiedPostgres.Generation != claim.Generation
            || verifiedPostgres.VerifiedIdentity is not { } pg || pg.Database != claim.PostgresDatabase || pg.Principal != claim.RuntimePrincipal
            || admission.Provisioning.NatsProcessIdentity is not { } nats || string.IsNullOrWhiteSpace(nats.ServerId)
            || admission.Provisioning.NatsAccount != claim.NatsAccount
            || admission.Provisioning.PostgresDatabase != claim.PostgresDatabase)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.OWNED_RESOURCE_ASSOCIATION_REQUIRED");
        if (sources.IsDefaultOrEmpty || sources.Length > admission.MaximumEvents
            || sources.Select(s => s.Id).Distinct().Count() != sources.Length
            || sources.Any(s => !admission.AllowedAuditStreams.Contains(s.AggregateId, StringComparer.Ordinal)))
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.AUDIT_SOURCES_REQUIRED");
        foreach (var source in sources) using (source.ReadPayload(limits)) { }
        if(originalSources.IsDefault || originalSources.Length!=sources.Length)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.ORIGINAL_ENCODED_ROSTER_REQUIRED");
        // Install the qualified hard byte budget BEFORE resolving any normal NATS client.
        var sdk = SnapshotQualifiedSdk.Install(binding, owner);
        var evidence = ImmutableArray.CreateBuilder<NormalAuditSourceEvidence>();
        var started = false; var stopped = false;
        NormalAuditBoundServices? services = null;
        Ifm.SnapshotControllerProbe.PrivateSnapshotObservationResult? baseline = null, final = null;
        Exception? primaryFailure = null;
        try
        {
            await prepareSchemas(token);
            baseline = await owner.RunIoAsync(observe, token);
            NormalAuditFreshBaseline.Require(baseline);
            services = resolve();
            if (services.Nats.ConnectionManager.AuthenticationPrincipal != claim.RuntimePrincipal)
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.NATS_PRINCIPAL_MISMATCH");
            var client = await owner.RunIoAsync(async ct => await services.Nats.ConnectionManager.GetClientAsync(services.Nats.Url, ct), token);
            if (services.Nats.ConnectionManager.BoundEndpoint != "nats://127.0.0.1:14222" || client.Connection.ServerInfo?.Id != nats.ServerId)
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.NATS_SERVER_IDENTITY_MISMATCH");
            // Confirm the actual normal transaction path, not just an external observer DSN.
            await owner.RunIoAsync(ct => services.Transactions.ExecuteReadOnlySnapshotAsync(async (tx, cancellation) =>
            {
                var actual = await tx.QueryAsync("SELECT current_database(),current_user", [], r => (r.GetString(0), r.GetString(1)), cancellation);
                if (actual.Count != 1 || actual[0] != (pg.Database, pg.Principal))
                    throw new InvalidDataException("NORMAL.AUDIT_PROBE.NORMAL_POSTGRES_IDENTITY_MISMATCH");
                return true;
            }, ct), token);
            await owner.RunIoAsync(async ct => { await services.Projector.StartAsync(services.Context, ct); return true; }, token);
            started = true;
            await owner.RunIoAsync(async ct => { await control.ProjectorReadyAndAwaitRunningAsync(ct); return true; }, token);
            foreach (var source in admission.FirstSourceDiagnostic?sources.Take(1):sources)
            {
                control.RequireRunning();var commitStarted=owner.PhysicalTime.GetTimestamp();
                var receipt = await owner.RunIoAsync(async ct => {var appended=await services.Appender.TryAppendAsync(source, ct);admission.Diagnostics?.Appended(source.Id,appended);return appended;}, token);
                var commitNs=checked(owner.PhysicalTime.GetElapsedTime(commitStarted).Ticks*100);var projectionStarted=owner.PhysicalTime.GetTimestamp();
                if (receipt.Committed != true) throw new InvalidDataException("NORMAL.AUDIT_PROBE.SOURCE_COMMIT_UNCONFIRMED");
                var revision = await owner.RunIoAsync(ct => services.Originals.RevisionAsync(source, ct), token);
                var caughtUp = false;
                for (var poll = 0; poll < admission.MaximumPolls && !caughtUp; ++poll)
                {
                    var progress = await owner.RunIoAsync(ct => services.Transactions.ExecuteReadOnlySnapshotAsync(
                        (tx, cancellation) => services.Queries.ProgressAsync(tx, source.AggregateId, revision, cancellation), ct), token);
                    caughtUp = progress.CaughtUp;
                    if (!caughtUp) await Task.Delay(TimeSpan.FromMilliseconds(admission.PollMilliseconds), owner.PhysicalTime, token);
                }
                if (!caughtUp) throw new InvalidDataException("NORMAL.AUDIT_PROBE.PROJECTION_REMAINS_BEHIND");
                evidence.Add(new(source.Id, source.AggregateId, revision, source.PayloadSha256, true, receipt.ProjectionDeliveryAccepted,commitNs,checked(owner.PhysicalTime.GetElapsedTime(projectionStarted).Ticks*100)));
            }
            final = await owner.RunIoAsync(observe, token);
            if(!admission.FirstSourceDiagnostic)Ifm.SnapshotControllerProbe.PrivateSnapshotObservation.RequireComplete(final);
            if(final.SourceEvents.Length!=(admission.FirstSourceDiagnostic?1:sources.Length))
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.POST_APPEND_SOURCE_ROSTER");
            for(var index=0;index<(admission.FirstSourceDiagnostic?1:sources.Length);index++)
            {
                var input=sources[index];var original=originalSources[index];
                var actual=final.SourceEvents.SingleOrDefault(s=>s.EventId==input.Id);
                if(actual is null || actual.Stream!=input.AggregateId || actual.PayloadSha256!=input.PayloadSha256
                    || actual.EncodedEventSha256!=original.EncodedSha256 || actual.Revision!=original.OriginalStreamRevision
                    || actual.Type!=input.GetType().AssemblyQualifiedName && actual.Type!=input.GetType().FullName)
                    throw new InvalidDataException("NORMAL.AUDIT_PROBE.POST_APPEND_ORIGINAL_SOURCE_CORRESPONDENCE");
            }
            if (final.FinancialStateSha256 != baseline.FinancialStateSha256)
                throw new InvalidDataException("NORMAL.AUDIT_PROBE.FINANCIAL_CANARY_CHANGED");
            if (facade.DeniedPortfolioReadAttempts != 0) throw new InvalidDataException("NORMAL.AUDIT_PROBE.LEGACY_FINANCIAL_READ_ATTEMPTED");
        }
        catch (Exception error) { admission.Diagnostics?.Record("NormalAuditDriver",error);primaryFailure = error; throw; }
        finally
        {
            // Even partially failed startup owns cleanup. Existing SDK cleanup reserve is retained.
            using var cleanup = sdk.EstablishedCleanup();
            if (services is not null)
            {
                try { await owner.RunCleanupAsync(async ct => { await services.Projector.StopAsync(ct); stopped = true; return true; }, CancellationToken.None); }
                catch (Exception cleanupFailure) when (primaryFailure is not null)
                { throw new AggregateException("Normal audit failed and cleanup also failed.", primaryFailure, cleanupFailure); }
            }
        }
        return new(evidence.ToImmutable(), started, stopped, facade.DeniedPortfolioReadAttempts,
            (admission.FirstSourceDiagnostic?"Diagnostic.FirstSourceOnly.NotAcceptance. ":"")+"Actual normal source/projector progress evidence only. Independent full SQL/source correspondence, financial canary, SDK/process/resource retirement and preservation verifier remain mandatory; no strategy or financial acceptance is inferred.", baseline, final);
    }
}

internal sealed record NormalAuditBoundServices(IntrinsicTimeStrategyWorkflowEventProjector Projector,
    IntrinsicTimeStrategyWorkflowCommandContext Context, EsDailySnapshotAuditAppender Appender,
    IPostgresEventTransaction Transactions, EsDailyCommittedAuditReader Originals, EsDailySnapshotQueries Queries, NormalAuditNatsOptions Nats);
