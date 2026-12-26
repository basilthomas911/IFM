using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32.SafeHandles;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

namespace Ifm.SnapshotControllerProbe;

internal sealed record PrivateResourceProcessObservation(int Pid, long StartedUtcTicks, string Image,
    string ImageSha256, int? ParentPid, string Role, string State, bool RequiredAlive);
internal sealed record PrivateResourceScopeObservation(Guid RunId, long Generation, DateTimeOffset AtUtc,
    string Stage, int ScannedProcesses, int SnapshotScans, PrivateResourceProcessObservation[] Processes, OwnedDiskScope[] Disks,
    long RemainingOriginalBytes, double ProcessScanMilliseconds);
internal sealed record PrivateNativeSamplerQualification(int Version, string Scope, int PostmasterPid,
    long PostmasterStartedUtcTicks, string PostgresImageSha256, string DataDirectory, string SystemIdentifier,
    int ActualSqlBackendPid, PrivateResourceProcessObservation[] Descendants, int ScannedProcesses,
    bool ReadOnlyConnectionClosed, string BackendAfterClose, bool WrongStartRejected, bool WrongImageRejected,
    bool StrategyAdmission, double PhysicalMilliseconds);

internal sealed partial class PrivateControllerEnvironment
{
    public static async Task<PrivateNativeSamplerQualification> QualifyNativeSamplerAsync(string privateOwnerPath, CancellationToken token = default)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows Toolhelp qualification required");
        var elapsed = Stopwatch.StartNew(); using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromSeconds(5));
        void Bound() { deadline.Token.ThrowIfCancellationRequested(); if (elapsed.Elapsed > TimeSpan.FromSeconds(5)) throw new SupervisionException("SUPERVISION.NATIVE_SAMPLER_QUALIFICATION_TIMEOUT"); }
        var metadata = WorkerV2Files.ReadJson<JsonObject>(privateOwnerPath, 65536);
        string Value(string key) => metadata[key]!.GetValue<string>();
        if (Value("Schema") != "IFM.W04.PrivateComponentPostgres.v1" || metadata["OriginalClusterStarted"]!.GetValue<bool>()) throw new InvalidDataException("Guarded fresh private postgres metadata required");
        var component = Value("ComponentRoot"); WorkerBridgeFiles.Owned(component, privateOwnerPath); WorkerBridgeFiles.Owned(component, Value("DataDirectory"));
        WorkerBridgeFiles.RequireNoLinks(component); WorkerBridgeFiles.Owned(component, Value("InfrastructureMarkerPath"));
        var marker = WorkerV2Files.Read(Value("InfrastructureMarkerPath"), 65536);
        if (WorkerV2Files.Hash(marker) != Value("InfrastructureMarkerSha256")) throw new SupervisionException("SUPERVISION.PRIVATE_INFRASTRUCTURE_MARKER");
        var expected = new WorkerProcessIdentity(metadata["ProcessId"]!.GetValue<int>(), metadata["StartedUtcTicks"]!.GetValue<long>(), Value("ExecutablePath"), Value("ExecutableSha256"));
        var live = PrivateProcessSampler.ReadLive(expected.ProcessId) ?? throw new SupervisionException("SUPERVISION.PRIVATE_POSTMASTER_ABSENT");
        PrivateProcessSampler.RequireExactKernelIdentity(expected, live); WorkerBridgeFiles.RequireNoLinks(expected.ExecutablePath);
        using var image = new FileStream(expected.ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (image.Length is < 1 or > 536870912) throw new SupervisionException("SUPERVISION.PRIVATE_POSTGRES_IMAGE_BOUND");
        using (var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256)) {
            var buffer = new byte[65536]; int count; while ((count = image.Read(buffer)) > 0) { Bound(); hash.AppendData(buffer, 0, count); }
            if (Convert.ToHexStringLower(hash.GetHashAndReset()) != expected.ExecutableSha256) throw new SupervisionException("SUPERVISION.PRIVATE_POSTGRES_IMAGE_HASH");
        }
        WorkerBridgeFiles.Owned(component, Value("AdministratorSecretFile")); WorkerBridgeFiles.RequireNoLinks(Value("AdministratorSecretFile"));
        var secret = WorkerV2Files.Read(Value("AdministratorSecretFile"), 4096);
        var connection = new NpgsqlConnectionStringBuilder { Host = "127.0.0.1", Port = 15432, Database = "postgres", Username = Value("Administrator"), Password = Encoding.UTF8.GetString(secret), Pooling = false, Timeout = 3, CommandTimeout = 3 };
        int backend; var descendants = new List<PrivateResourceProcessObservation>(); int scanned;
        await using (var db = new NpgsqlConnection(connection.ConnectionString)) {
            await db.OpenAsync(deadline.Token); await using var tx = await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, deadline.Token);
            await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", db, tx)) await readOnly.ExecuteNonQueryAsync(deadline.Token);
            await using (var query = new NpgsqlCommand("SELECT pg_backend_pid(),current_setting('data_directory'),(pg_control_system()).system_identifier::text,current_setting('transaction_read_only')", db, tx) { CommandTimeout = 3 }) {
                await using var row = await query.ExecuteReaderAsync(deadline.Token);
                if (!await row.ReadAsync(deadline.Token)) throw new SupervisionException("SUPERVISION.PRIVATE_SQL_IDENTITY_ABSENT"); backend = row.GetInt32(0);
                if (!Path.GetFullPath(row.GetString(1)).Equals(Path.GetFullPath(Value("DataDirectory")), StringComparison.OrdinalIgnoreCase)
                    || row.GetString(2) != Value("PostgresSystemIdentifier") || row.GetString(3) != "on") throw new SupervisionException("SUPERVISION.PRIVATE_SQL_INSTANCE_MISMATCH");
            }
            var tree = PrivateProcessSampler.ReadTree(Bound); scanned = tree.Count;
            if (!tree.ContainsKey(expected.ProcessId)) throw new SupervisionException("SUPERVISION.PRIVATE_POSTMASTER_NOT_IN_TOOLHELP");
            var queue = new Queue<(int Pid, int Depth, long Created)>(); queue.Enqueue((expected.ProcessId, 0, expected.ProcessStartedUtcTicks)); var visited = new HashSet<int> { expected.ProcessId };
            while (queue.TryDequeue(out var parent)) foreach (var child in tree.Values.Where(p => p.Parent == parent.Pid)) {
                Bound(); if (!visited.Add(child.Pid) || parent.Depth >= 16 || descendants.Count >= 63) throw new SupervisionException("SUPERVISION.PRIVATE_PG_TREE_BOUND");
                if (PrivateProcessSampler.ReadLive(child.Pid) is not { } actual) continue;
                if (actual.Started < parent.Created || !Path.GetFullPath(actual.Image).Equals(Path.GetFullPath(expected.ExecutablePath), StringComparison.OrdinalIgnoreCase)
                    || !child.Image.Equals(Path.GetFileName(expected.ExecutablePath), StringComparison.OrdinalIgnoreCase)) throw new SupervisionException("SUPERVISION.PRIVATE_PG_CHILD_IDENTITY");
                descendants.Add(new(child.Pid, actual.Started, actual.Image, expected.ExecutableSha256, parent.Pid, "PostgresDescendant", "AuthenticatedLive", false));
                queue.Enqueue((child.Pid, parent.Depth + 1, actual.Started));
            }
            if (!descendants.Any(p => p.Pid == backend)) throw new SupervisionException("SUPERVISION.ACTUAL_SQL_BACKEND_NOT_IN_PG_DESCENDANTS");
            await tx.CommitAsync(deadline.Token);
        }
        bool Reject(WorkerProcessIdentity wrong) { try { PrivateProcessSampler.RequireExactKernelIdentity(wrong, live); return false; } catch (SupervisionException) { return true; } }
        var wrongStart = Reject(expected with { ProcessStartedUtcTicks = checked(expected.ProcessStartedUtcTicks + 1) });
        var wrongImage = Reject(expected with { ExecutablePath = expected.ExecutablePath + ".wrong-image" });
        if (!wrongStart || !wrongImage) throw new SupervisionException("SUPERVISION.PRIVATE_IDENTITY_NEGATIVE_NOT_REJECTED");
        var final = PrivateProcessSampler.ReadLive(expected.ProcessId) ?? throw new SupervisionException("SUPERVISION.PRIVATE_POSTMASTER_EXITED"); PrivateProcessSampler.RequireExactKernelIdentity(expected, final); Bound();
        var after = PrivateProcessSampler.ReadLive(backend); var state = after is null ? "ExitedNormally" : "StillLiveAtReadOnlyConnectionCloseCut";
        if (after is { } value && !descendants.Any(p => p.Pid == backend && p.StartedUtcTicks == value.Started && Path.GetFullPath(p.Image).Equals(Path.GetFullPath(value.Image), StringComparison.OrdinalIgnoreCase))) throw new SupervisionException("SUPERVISION.PRIVATE_BACKEND_PID_REUSED");
        return new(1, "ActualPrivateWindowsToolhelpAndReadOnlySqlBackendMembership", expected.ProcessId, expected.ProcessStartedUtcTicks,
            expected.ExecutableSha256, Value("DataDirectory"), Value("PostgresSystemIdentifier"), backend, descendants.ToArray(), scanned, true, state, wrongStart, wrongImage, false, elapsed.Elapsed.TotalMilliseconds);
    }
    readonly object resourceObservationGate = new();
    readonly List<PrivateResourceScopeObservation> resourceScopeHistory = [];
    readonly List<(Guid RunId, long Generation, string Stage, ResourceWatchdog Watch)> resourceWatches = [];
    long resourceScopesDropped;
    public IReadOnlyList<PrivateResourceScopeObservation> ResourceScopeObservations {
        get { lock (resourceObservationGate) return resourceScopeHistory.ToArray(); }
    }
    public object ResourceMonitoringSummary {
        get { lock (resourceObservationGate) return new { Version = 1, Scope = "AuthenticatedControllerSnapshotWorkerBackendAndPostgresDescendants",
            SamplingCadencePhysicalSeconds = 1, InstantaneousOsCap = false, DroppedScopeObservations = resourceScopesDropped,
            Samples = resourceWatches.Select(w => new { w.RunId, w.Generation, w.Stage, w.Watch.LastSample, w.Watch.SampleFailures }).ToArray() }; }
    }
    void BeginMonitoring(CaseResourcePlan plan)
    {
        Store.RequireCurrent(Lease); var key = (plan.Attempt.RunId, plan.Attempt.Generation);
        if (monitors.ContainsKey(key)) throw new InvalidDataException("SNAPSHOT.CONTROLLER.MONITOR_ALREADY_BOUND");
        monitors.Add(key, CreateResourceMonitor(plan, false));
    }
    IDisposable BeginCleanupMonitoring(CaseResourcePlan plan)
    {
        if (plan.Attempt.EffectOperationId is null) throw new InvalidDataException("SNAPSHOT.CONTROLLER.ADMINISTRATIVE_RESET_OWNER_REQUIRED");
        return CreateResourceMonitor(plan, true);
    }
    IDisposable CreateResourceMonitor(CaseResourcePlan plan, bool cleanup)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("SNAPSHOT.CONTROLLER.WINDOWS_PROCESS_SCOPE_REQUIRED");
        var budget = Owner(plan.Attempt);
        var sampler = new PrivateProcessSampler(this, plan, TimeSpan.FromSeconds(Math.Min(1, budget.Profile.IoSeconds)), cleanup);
        var watch = new ResourceWatchdog(budget, new ResourceScanBounds(MaximumEntries: 100000, MaximumDepth: 64,
            MaximumDuration: TimeSpan.FromSeconds(Math.Min(5, budget.Profile.IoSeconds))));
        IDisposable? monitoring = null;
        try {
            // Immediate scope authentication occurs before a timer can hide a setup failure.
            _ = sampler.Sample();
            var activeMonitor = watch.BeginMonitoringResources(sampler.Sample, budget.PhysicalTime); monitoring = activeMonitor;
            lock (resourceObservationGate) {
                if (resourceWatches.Count >= 32) throw new InvalidDataException("SNAPSHOT.CONTROLLER.MONITOR_ATTEMPT_BOUND");
                resourceWatches.Add((plan.Attempt.RunId, plan.Attempt.Generation, cleanup ? "AdministrativeReset" : "Case", watch));
            }
            return new Scope(() => { activeMonitor.Dispose(); sampler.Dispose(); });
        } catch { monitoring?.Dispose(); sampler.Dispose(); throw; }
    }

    /// <summary>Read-only sampled scope. No process creation, termination, privilege change or DB query.</summary>
    sealed class PrivateProcessSampler : IDisposable
    {
        const int MaximumProcesses = 64, MaximumTreeDepth = 16, MaximumSnapshotProcesses = 32768;
        readonly PrivateControllerEnvironment environment; readonly CaseResourcePlan plan; readonly TimeSpan duration; readonly bool cleanup;
        readonly object gate = new(); readonly WorkerProcessIdentity controller; readonly CaseOwnedProcessIdentity postmaster;
        readonly Dictionary<int, WorkerProcessIdentity> identities = [];
        readonly Dictionary<string, (string Hash, FileStream Handle)> images = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> receipts = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<int, int> pgParents = [];
        SnapshotConsumedPackageManifest? package; bool disposed; int snapshotScans;
        public PrivateProcessSampler(PrivateControllerEnvironment environment, CaseResourcePlan plan, TimeSpan duration, bool cleanup)
        {
            this.environment = environment; this.plan = plan; this.duration = duration; this.cleanup = cleanup;
            controller = WorkerV2Files.CurrentProcess();
            postmaster = new(environment.config["ProcessId"]!.GetValue<int>(), environment.config["StartedUtcTicks"]!.GetValue<long>(),
                environment.Text("ExecutablePath"), environment.Text("ExecutableSha256"));
            if (cleanup) {
                environment.Store.RequireCurrent(environment.Lease);
                var state = environment.Store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json);
                if (state?.Current is not { Worker: ControlWorkerState.Joined, AdmissionClosed: true, WorkerIdentity: { } worker } current
                    || current.RunId != plan.Attempt.RunId || current.Generation != plan.Attempt.Generation || state.ActiveReset is not { } reset
                    || reset.OperationId != plan.Attempt.EffectOperationId || reset.ControllerEpoch != environment.Lease.Epoch
                    || worker.ProtocolVersion != SnapshotWorkerControlIdentity.EpochFenceProtocol || worker.WorkerToken == Guid.Empty)
                    throw new SupervisionException("SUPERVISION.CLEANUP_ACTUAL_WORKER_JOIN_REQUIRED");
                if (ReadLive(worker.ProcessId) is not null) throw new SupervisionException("SUPERVISION.CLEANUP_WORKER_STILL_LIVE_OR_PID_REUSED");
            }
        }
        void Fence()
        {
            environment.Store.RequireCurrent(environment.Lease);
            var state = environment.Store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json);
            if (state?.Current is not { } current || current.RunId != plan.Attempt.RunId || current.Generation != plan.Attempt.Generation
                || current.SubmittedRequestSha256 != plan.Attempt.SubmittedRequestSha256 || current.ResolvedCaseSha256 != plan.Attempt.ResolvedCaseSha256
                || plan.Attempt.OwnerEpoch != environment.Lease.Epoch) throw new SupervisionException("SUPERVISION.CONTROLLER_SCOPE_FENCED");
        }
        public (IReadOnlyList<OwnedProcessIdentity> Processes, IReadOnlyList<OwnedDiskScope> Disks, long RemainingOriginalBytes) Sample()
        {
            lock (gate) {
                ObjectDisposedException.ThrowIf(disposed, this); var elapsed = Stopwatch.StartNew(); snapshotScans = 0; Fence();
                var backendScope = environment.backend.GetOwnedObservationScope(plan, Fence);
                if (backendScope.RunId != plan.Attempt.RunId || backendScope.Generation != plan.Attempt.Generation) throw new SupervisionException("SUPERVISION.BACKEND_SCOPE_SUBJECT");
                var observed = new List<PrivateResourceProcessObservation>(); var owned = new Dictionary<int, OwnedProcessIdentity>();
                void Add(WorkerProcessIdentity pin, bool required, string role, int? parent = null) {
                    var actual = Authenticate(pin, required, elapsed);
                    observed.Add(new(pin.ProcessId, pin.ProcessStartedUtcTicks, pin.ExecutablePath, pin.ExecutableSha256, parent, role, actual ? "AuthenticatedLive" : "ExitedNormally", required));
                    if (!actual) return;
                    if (owned.TryGetValue(pin.ProcessId, out var prior) && prior.StartedUtcTicks != pin.ProcessStartedUtcTicks) throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_PID_REUSE");
                    owned[pin.ProcessId] = new(pin.ProcessId, pin.ProcessStartedUtcTicks, required || owned.GetValueOrDefault(pin.ProcessId)?.RequiredAlive == true);
                    if (owned.Count > MaximumProcesses) throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_BOUND");
                }
                Add(controller, true, "Controller");
                foreach (var process in backendScope.Processes) Add(new(process.ProcessId, process.StartedUtcTicks, process.ExecutablePath, process.ExecutableSha256), process.RequiredAlive, "Backend");
                Add(new(postmaster.ProcessId, postmaster.StartedUtcTicks, postmaster.ExecutablePath, postmaster.ExecutableSha256), true, "Postmaster");
                var tree = ProcessTree(elapsed);
                if (!tree.ContainsKey(postmaster.ProcessId)) throw new SupervisionException("SUPERVISION.POSTMASTER_SNAPSHOT_ABSENT");
                if (!cleanup) ReadWorker(Add, elapsed, tree);
                var pending = new Queue<(int Pid, int Depth, long Started)>();
                pending.Enqueue((postmaster.ProcessId, 0, postmaster.StartedUtcTicks)); var visited = new HashSet<int> { postmaster.ProcessId };
                while (pending.TryDequeue(out var parent)) {
                    foreach (var child in tree.Values.Where(p => p.Parent == parent.Pid)) {
                        Bound(elapsed);
                        if (!visited.Add(child.Pid)) throw new SupervisionException("SUPERVISION.PG_PROCESS_CYCLE");
                        if (parent.Depth >= MaximumTreeDepth) throw new SupervisionException("SUPERVISION.PG_PROCESS_DEPTH");
                        var live = ReadLive(child.Pid); if (live is null) continue; // Snapshot child can exit normally before authentication.
                        if (live.Value.Started < parent.Started || !SamePath(live.Value.Image, postmaster.ExecutablePath)
                            || !string.Equals(child.Image, Path.GetFileName(postmaster.ExecutablePath), StringComparison.OrdinalIgnoreCase)) throw new SupervisionException("SUPERVISION.PG_DESCENDANT_IDENTITY");
                        if (pgParents.TryGetValue(child.Pid, out var priorParent) && priorParent != parent.Pid) throw new SupervisionException("SUPERVISION.PG_PARENT_CHAIN_CHANGED");
                        if (pgParents.Count >= 256 && !pgParents.ContainsKey(child.Pid)) throw new SupervisionException("SUPERVISION.PG_PARENT_HISTORY_BOUND");
                        pgParents[child.Pid] = parent.Pid;
                        var pin = new WorkerProcessIdentity(child.Pid, live.Value.Started, postmaster.ExecutablePath, postmaster.ExecutableSha256);
                        Add(pin, false, "PostgresDescendant", parent.Pid); pending.Enqueue((child.Pid, parent.Depth + 1, live.Value.Started));
                    }
                }
                // Reused live PIDs may no longer be children; never silently discard a prior authenticated identity.
                foreach (var pin in identities.Values.ToArray()) {
                    if (!Authenticate(pin, false, elapsed)) continue;
                    if (!owned.ContainsKey(pin.ProcessId)) throw new SupervisionException("SUPERVISION.LIVE_PROCESS_LOST_OWNERSHIP_CHAIN");
                }
                var disks = backendScope.DiskScopes.ToList();
                void Disk(string path, ResourceDiskKind kind) { path = Path.GetFullPath(path); if (!disks.Any(d => SamePath(d.Path, path))) disks.Add(new(path, kind)); }
                var mutable = plan.Validate().MutableDirectory;
                Disk(environment.root, ResourceDiskKind.Mutable);
                Disk(Path.Combine(environment.runtime, "preserved"), ResourceDiskKind.Originals);
                Disk(environment.ControlRoot, ResourceDiskKind.Mutable); Disk(Path.Combine(mutable, "inputs"), ResourceDiskKind.Staging);
                Disk(Path.Combine(mutable, "originals"), ResourceDiskKind.Originals); Disk(Path.Combine(mutable, "tmp"), ResourceDiskKind.Temporary); Disk(Path.Combine(mutable, "scratch"), ResourceDiskKind.Scratch);
                if (disks.Count > 64) throw new SupervisionException("SUPERVISION.DISK_SCOPE_BOUND"); Fence(); Bound(elapsed);
                var observation = new PrivateResourceScopeObservation(plan.Attempt.RunId, plan.Attempt.Generation, DateTimeOffset.UtcNow,
                    cleanup ? "AdministrativeReset" : "Case", tree.Count, snapshotScans, observed.ToArray(), disks.ToArray(), backendScope.RemainingMandatoryOriginalBytes, elapsed.Elapsed.TotalMilliseconds);
                lock (environment.resourceObservationGate) {
                    if (environment.resourceScopeHistory.Count == 64) { environment.resourceScopeHistory.RemoveAt(0); environment.resourceScopesDropped++; }
                    environment.resourceScopeHistory.Add(observation);
                }
                return (owned.Values.ToArray(), disks, backendScope.RemainingMandatoryOriginalBytes);
            }
        }
        void ReadWorker(Action<WorkerProcessIdentity, bool, string, int?> add, Stopwatch elapsed, Dictionary<int, TreeEntry> tree)
        {
            var mutable = plan.Validate().MutableDirectory;
            var planPath = Path.Combine(environment.ControlRoot, "snapshot-launch-plans", $"{plan.Attempt.RunId:N}-{plan.Attempt.Generation}.json");
            if (ReadReceipt(planPath, elapsed) is not { } planBytes) return;
            var launch = JsonSerializer.Deserialize<SnapshotWorkerLaunchPlan>(planBytes, WorkerV2Files.Json) ?? throw new SupervisionException("SUPERVISION.SNAPSHOT_LAUNCH_PLAN");
            package ??= JsonSerializer.Deserialize<SnapshotConsumedPackageManifest>(ReadPinned(environment.artifacts.Package, elapsed), new JsonSerializerOptions { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow }) ?? throw new SupervisionException("SUPERVISION.SNAPSHOT_PACKAGE");
            if (package.ProfileId != environment.binding.Manifest.ProfileId || package.Qualification != "BootstrapReady"
                || !package.Files.Contains(launch.Executable) || Path.GetFileName(launch.Executable.Path) != "SnapshotWorker.exe") throw new SupervisionException("SUPERVISION.SNAPSHOT_EXECUTABLE_PIN");
            WorkerBridgeFiles.Owned(mutable, launch.Invocation.Path);
            var input = JsonSerializer.Deserialize<SnapshotWorkerInvocation>(ReadPinned(launch.Invocation, elapsed), WorkerV2Files.Json) ?? throw new SupervisionException("SUPERVISION.SNAPSHOT_INVOCATION");
            if (input.Subject.RunId != plan.Attempt.RunId || input.Subject.Generation != plan.Attempt.Generation || input.Subject.SubmittedRequestSha256 != plan.Attempt.SubmittedRequestSha256
                || input.Subject.ResolvedCaseSha256 != plan.Attempt.ResolvedCaseSha256 || input.ControllerId != environment.Lease.ControllerId || input.ControllerEpoch != environment.Lease.Epoch
                || input.Controller != controller || input.Package != environment.artifacts.Package || input.WorkerAssembly != package.EntryAssembly || input.ProfileManifest != environment.artifacts.Profile
                || !SamePath(input.MutableDirectory, mutable) || !SamePath(input.ProtocolDirectory, Path.Combine(mutable, "protocol"))) throw new SupervisionException("SUPERVISION.SNAPSHOT_INVOCATION_SCOPE");
            var launchProcess = ReadReceipt(Path.Combine(input.ProtocolDirectory, "snapshot-launch-process.json"), elapsed);
            WorkerProcessIdentity? actual = launchProcess is null ? null : JsonSerializer.Deserialize<WorkerProcessIdentity>(launchProcess, WorkerV2Files.Json);
            if (actual is not null) {
                if (!SamePath(actual.ExecutablePath, launch.Executable.Path) || actual.ExecutableSha256 != launch.Executable.Sha256) throw new SupervisionException("SUPERVISION.SNAPSHOT_IMAGE_MISMATCH");
                RequireWorkerParent(actual, tree, elapsed);
                add(actual, false, "SnapshotLaunch", controller.ProcessId);
            }
            var receipt = ReadReceipt(Path.Combine(input.ProtocolDirectory, "snapshot-worker-ownership.json"), elapsed);
            if (receipt is null) return;
            var owner = JsonSerializer.Deserialize<SnapshotWorkerOwnership>(receipt, WorkerV2Files.Json) ?? throw new SupervisionException("SUPERVISION.SNAPSHOT_OWNERSHIP");
            if (owner.Contract != "CaseSnapshotWorker.v1" || owner.Version != 1 || owner.RunId != input.Subject.RunId || owner.Generation != input.Subject.Generation
                || owner.WorkerToken != input.WorkerToken || owner.InvocationSha256 != launch.Invocation.Sha256 || owner.ProfileSha256 != input.ProfileManifest.Sha256
                || owner.PackageSha256 != input.Package.Sha256 || owner.WorkerAssemblySha256 != input.WorkerAssembly.Sha256
                || actual is not null && owner.Worker != actual || !SamePath(owner.Worker.ExecutablePath, launch.Executable.Path) || owner.Worker.ExecutableSha256 != launch.Executable.Sha256)
                throw new SupervisionException("SUPERVISION.SNAPSHOT_OWNERSHIP_SCOPE");
            RequireWorkerParent(owner.Worker, tree, elapsed);
            add(owner.Worker, false, "SnapshotWorker", controller.ProcessId);
        }
        void RequireWorkerParent(WorkerProcessIdentity pin, Dictionary<int, TreeEntry> tree, Stopwatch elapsed)
        {
            if (ReadLive(pin.ProcessId) is not { } live) return;
            // Launch may legitimately occur after the first Toolhelp cut but before its ownership receipt is read.
            // At most one new cut is allowed; a live process still lacking a chain remains a failure.
            if (!tree.ContainsKey(pin.ProcessId) && snapshotScans < 2) {
                var newer = ProcessTree(elapsed); tree.Clear(); foreach (var item in newer) tree.Add(item.Key, item.Value);
                if (ReadLive(pin.ProcessId) is not { } current) return; live = current;
            }
            if (live.Started != pin.ProcessStartedUtcTicks || pin.ProcessStartedUtcTicks < controller.ProcessStartedUtcTicks
                || !tree.TryGetValue(pin.ProcessId, out var entry) || entry.Parent != controller.ProcessId)
                throw new SupervisionException("SUPERVISION.SNAPSHOT_PARENT_OR_CREATION");
        }
        byte[]? ReadReceipt(string path, Stopwatch elapsed)
        {
            Bound(elapsed); WorkerBridgeFiles.Owned(environment.root, path); WorkerBridgeFiles.RequireNoLinks(path);
            if (!File.Exists(path)) { if (receipts.ContainsKey(path)) throw new SupervisionException("SUPERVISION.PROCESS_RECEIPT_DISAPPEARED"); return null; }
            var bytes = WorkerV2Files.Read(path, 1048576); WorkerV2Files.RejectDuplicateProperties(bytes);
            var hash = WorkerV2Files.Hash(bytes);
            if (receipts.TryGetValue(path, out var old) && old != hash) throw new SupervisionException("SUPERVISION.PROCESS_RECEIPT_CHANGED");
            if (receipts.Count >= 8 && !receipts.ContainsKey(path)) throw new SupervisionException("SUPERVISION.PROCESS_RECEIPT_BOUND");
            receipts[path] = hash; Bound(elapsed); return bytes;
        }
        byte[] ReadPinned(WorkerPinnedFile pin, Stopwatch elapsed)
        {
            Bound(elapsed);
            if (pin.Bytes is < 1 or > 16777216) throw new SupervisionException("SUPERVISION.PROCESS_MANIFEST_BOUND");
            var bytes = WorkerV2Files.Read(pin.Path, 16777216);
            if (bytes.LongLength != pin.Bytes || WorkerV2Files.Hash(bytes) != pin.Sha256) throw new SupervisionException("SUPERVISION.PROCESS_MANIFEST_PIN");
            WorkerV2Files.RejectDuplicateProperties(bytes); Bound(elapsed); return bytes;
        }
        bool Authenticate(WorkerProcessIdentity pin, bool required, Stopwatch elapsed)
        {
            Bound(elapsed);
            var live = ReadLive(pin.ProcessId);
            if (live is null) { if (required) throw new SupervisionException("SUPERVISION.REQUIRED_PROCESS_EXITED"); return false; }
            RequireExactKernelIdentity(pin, live.Value);
            if (identities.TryGetValue(pin.ProcessId, out var prior) && prior != pin) throw new SupervisionException("SUPERVISION.PROCESS_PIN_CHANGED");
            if (identities.Count >= 256 && !identities.ContainsKey(pin.ProcessId)) throw new SupervisionException("SUPERVISION.PROCESS_IDENTITY_HISTORY_BOUND");
            var path = Path.GetFullPath(pin.ExecutablePath);
            if (images.TryGetValue(path, out var held)) {
                if (held.Hash != pin.ExecutableSha256) throw new SupervisionException("SUPERVISION.PROCESS_IMAGE_PIN_CHANGED");
            } else {
                if (images.Count >= 16 || pin.ExecutableSha256.Length != 64 || !pin.ExecutableSha256.All(char.IsAsciiHexDigitLower)) throw new SupervisionException("SUPERVISION.PROCESS_IMAGE_BOUND");
                WorkerBridgeFiles.RequireNoLinks(path);
                var image = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                try {
                    if (image.Length is < 1 or > 536870912) throw new SupervisionException("SUPERVISION.PROCESS_IMAGE_BYTE_BOUND");
                    using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
                    var buffer = new byte[65536]; int count;
                    while ((count = image.Read(buffer)) > 0) { Bound(elapsed); hash.AppendData(buffer, 0, count); }
                    if (Convert.ToHexStringLower(hash.GetHashAndReset()) != pin.ExecutableSha256) throw new SupervisionException("SUPERVISION.PROCESS_IMAGE_HASH");
                    images.Add(path, (pin.ExecutableSha256, image));
                } catch { image.Dispose(); throw; }
            }
            identities[pin.ProcessId] = pin; Bound(elapsed); return true;
        }
        void Bound(Stopwatch elapsed) { if (elapsed.Elapsed > duration) throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_SCAN_TIMEOUT"); }
        static bool SamePath(string a, string b) => Path.GetFullPath(a).Equals(Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        internal sealed record TreeEntry(int Pid, int Parent, string Image);
        Dictionary<int, TreeEntry> ProcessTree(Stopwatch elapsed)
        {
            if (++snapshotScans > 2) throw new SupervisionException("SUPERVISION.PROCESS_SNAPSHOT_RETRY_BOUND");
            return ReadTree(() => Bound(elapsed));
        }
        internal static Dictionary<int, TreeEntry> ReadTree(Action bound)
        {
            using var snapshot = CreateToolhelp32Snapshot(2, 0);
            if (snapshot.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Process snapshot failed");
            var result = new Dictionary<int, TreeEntry>(); var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            if (!Process32First(snapshot, ref entry)) { if (Marshal.GetLastWin32Error() != 18) throw new Win32Exception(Marshal.GetLastWin32Error(), "Process snapshot read failed"); return result; }
            do {
                bound(); if (result.Count >= MaximumSnapshotProcesses) throw new SupervisionException("SUPERVISION.GLOBAL_PROCESS_SCAN_BOUND");
                var id = checked((int)entry.Pid); if (!result.TryAdd(id, new(id, checked((int)entry.ParentPid), entry.Image))) throw new SupervisionException("SUPERVISION.PROCESS_SNAPSHOT_DUPLICATE");
                entry.Size = (uint)Marshal.SizeOf<ProcessEntry>();
            } while (Process32Next(snapshot, ref entry));
            if (Marshal.GetLastWin32Error() != 18) throw new Win32Exception(Marshal.GetLastWin32Error(), "Process snapshot continuation failed");
            return result;
        }
        internal static void RequireExactKernelIdentity(WorkerProcessIdentity pin, (long Started, string Image) live)
        {
            if (live.Started != pin.ProcessStartedUtcTicks || !SamePath(live.Image, pin.ExecutablePath)) throw new SupervisionException("SUPERVISION.LIVE_PROCESS_IDENTITY_REUSED");
        }
        internal static (long Started, string Image)? ReadLive(int pid)
        {
            using var process = OpenProcess(0x1000, false, pid);
            if (process.IsInvalid) {
                var error = Marshal.GetLastWin32Error();
                if (error is 87 or 1168) return null;
                throw new Win32Exception(error, "Process identity could not be authenticated");
            }
            if (!GetExitCodeProcess(process, out var status)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Process exit state unavailable");
            if (status != 259) return null;
            if (!GetProcessTimes(process, out var created, out _, out _, out _)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Process creation time unavailable");
            var text = new StringBuilder(32768); var capacity = (uint)text.Capacity;
            if (!QueryFullProcessImageName(process, 0, text, ref capacity)) {
                var error = Marshal.GetLastWin32Error();
                if (GetExitCodeProcess(process, out status) && status != 259) return null;
                throw new Win32Exception(error, "Process image unavailable");
            }
            var fileTime = checked(((long)created.High << 32) | created.Low);
            return (DateTime.FromFileTimeUtc(fileTime).Ticks, Path.GetFullPath(text.ToString()));
        }
        public void Dispose() { lock (gate) { if (disposed) return; disposed = true; foreach (var held in images.Values) held.Handle.Dispose(); images.Clear(); } }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ProcessEntry {
            public uint Size, Usage, Pid; public nuint DefaultHeap; public uint ModuleId, Threads, ParentPid; public int BasePriority; public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Image;
        }
        [StructLayout(LayoutKind.Sequential)] struct FileTime { public uint Low, High; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool Process32First(SafeFileHandle snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool Process32Next(SafeFileHandle snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", SetLastError = true)] static extern SafeFileHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetExitCodeProcess(SafeFileHandle process, out uint exitCode);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetProcessTimes(SafeFileHandle process, out FileTime created, out FileTime exited, out FileTime kernel, out FileTime user);
        [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool QueryFullProcessImageName(SafeFileHandle process, uint flags, StringBuilder image, ref uint size);
    }
}
