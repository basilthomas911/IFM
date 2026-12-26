using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
namespace Ifm.SnapshotNormalQualification;

public sealed record NormalAuditComponentProfileManifest(int Version, string Contract, WorkerPinnedFile Resources,
    WorkerPinnedFile EffectPolicy, SnapshotSdkSelection Sdk, SnapshotAuditLimits Audit,
    SnapshotTransportLimits Payload, NormalAuditTransportLimits Nats, int MaximumEvents, int MaximumPolls,
    int PollMilliseconds, int MaximumArtifactBytes, NormalAuditExternalProviders ExternalProviders,string NormalFactory="Core2420Compatibility.v1",string DiagnosticMode="FullAudit");
public sealed record NormalAuditExternalProviders(bool FmpEnabled);
public sealed record NormalAuditComponentEffects(int Version, string Contract, bool AuditAppend,
    bool AuditProjection, bool OwnedNats, bool StrategyEvaluation, bool FinancialCommit,
    bool NativeMarketData, bool DevelopmentResources);

/// <summary>Separate component recipe; not an accepted strategy/feed runtime profile.</summary>
public sealed record NormalAuditComponentProfile(NormalAuditComponentProfileManifest Manifest,
    SnapshotRuntimeProfileBinding Binding, EsDailyCanonicalLimits Limits)
{
    public const string ProfileId = "NormalAuditComponent.v1";
    public static NormalAuditComponentProfile Read(WorkerPinnedFile pin)
    {
        WorkerV2Files.Verify(pin);
        var manifest = WorkerV2Files.ReadJson<NormalAuditComponentProfileManifest>(pin.Path, 1048576);
        if (manifest.Version != 1 || manifest.Contract != ProfileId || manifest.MaximumEvents is < 1 or > 32
            || manifest.MaximumPolls is < 1 or > 256 || manifest.PollMilliseconds is < 1 or > 250
            || manifest.MaximumArtifactBytes is < 1024 or > 67108864
            || manifest.ExternalProviders != new NormalAuditExternalProviders(false)||manifest.NormalFactory is not("Core2420Compatibility.v1" or "SharedFactory.v1")||manifest.DiagnosticMode is not("FullAudit" or "FirstSourceFault.v1"))
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.COMPONENT_PROFILE");
        WorkerV2Files.Verify(manifest.Resources); WorkerV2Files.Verify(manifest.EffectPolicy);
        var resources = SupervisionProfile.Read(WorkerV2Files.Read(manifest.Resources.Path, 1048576), manifest.Resources.Sha256);
        var effects = WorkerV2Files.ReadJson<NormalAuditComponentEffects>(manifest.EffectPolicy.Path, 65536);
        if (effects != new NormalAuditComponentEffects(1, "NormalAuditEffects.v1", true, true, true, false, false, false, false))
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.COMPONENT_EFFECTS");
        manifest.Nats.Validate(resources); SnapshotQualifiedSdk.Verify(manifest.Sdk);
        var p = manifest.Payload;
        if (p.MaximumDepth is < 1 or > 128 || p.MaximumSnapshotBytes is < 1 or > 1048576
            || p.MaximumCollectionCount is < 1 or > 100000 || p.MaximumCaseBytes is < 1 or > 33554432)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.COMPONENT_PAYLOAD_LIMITS");
        var a = manifest.Audit;
        new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyAuditSinkOptions(a.MaximumItems,
            a.MaximumBytes, a.MaximumEvaluations, a.MaximumTrackingBytes, a.MaximumDiagnostics,
            TimeSpan.FromMilliseconds(a.AppendTimeoutMilliseconds), TimeSpan.FromMilliseconds(a.AppendJoinTimeoutMilliseconds),
            TimeSpan.FromMilliseconds(a.ShutdownTimeoutMilliseconds)).Validate();
        var recipe = new SnapshotResourceRecipe("NormalAuditComponent.Resources.v1", true, true, false, "NonExecuting", ["AuditProjection"]);
        var owners = SnapshotRuntimeProfiles.RequiredOwners.SetItem("Transport", "SnapshotRuntime.PinnedSdkOwner.v1")
            .SetItem("NormalComposition", "NormalRoot.ClosedAuditBoundary.v1").SetItem("AuditDelivery", "ExistingNormalProjector.v1");
        owners=manifest.NormalFactory=="SharedFactory.v1"?owners.SetItem("NormalFactory","SharedFactory.v1"):owners.SetItem("FrozenCoreCompatibility", "Core2420.MicrosoftToSimpleInjector.ActualProjectorSingleton.v1");
        // This enum carries only the existing SDK helper's nonfinancial capability.
        // No standard SnapshotRuntimeProfiles.Resolve acceptance or strategy call is claimed.
        var carrier = new SnapshotRuntimeProfileManifest(1, ProfileId, EsDailyProfile.SnapshotDecision,
            manifest.Resources, manifest.EffectPolicy.Sha256, recipe, new("SinglePreparation.v1", 1, p.MaximumSnapshotBytes),
            new(1000, 4, 4), owners, manifest.Sdk, manifest.Audit, manifest.Payload);
        return new(manifest, new(carrier, resources, new EsDailyHandoffCapability(ProfileId, true, false), pin.Sha256),
            new(p.MaximumDepth, p.MaximumSnapshotBytes, p.MaximumCollectionCount));
    }
}
