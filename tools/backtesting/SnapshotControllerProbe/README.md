# Snapshot controller probe

This isolated executable connects the actual CaseController, original physical budget owner, immutable snapshot materializer, process boundary and private PostgreSQL backend. It does not start Development or enable financial profiles.

Modes:

* `--verify-packages <controller-manifest> <worker-manifest>` holds and checks both private per-RID closures, actual loaded controller owners and shared worker/controller code identities. No strategy or database operation.
* `--qualify-native-sampler <private-owner.json> <new-evidence.json>` observes an already owned private native PostgreSQL instance through a readonly connection and bounded Windows process-tree sampling. No strategy admission.
* `--run <bootstrap-admission.json> <private-owner.json> <case-bundle> <new-evidence.json>` requires reviewed BootstrapReady controller/worker manifests and accepted component qualification pins. This mode remains uninvoked until SP09b/SP11a gates pass.

The controller and worker have separate entry/dependency manifests. The top-level admission pins both, the exact profile/effects/resources and accepted supervision/control/shared-source receipts. Both activated shared frameworks are required when the controller validates the worker closure. A component-only package cannot be relabeled after execution.

Case bundles contain immutable case.json/clock.json and optional source-artifacts.json metadata pins. SnapshotDecision and StatefulSnapshotSequence supply four target snapshots. ResearchComparison resolves its input-only observation scope from the exact pinned historical producer artifacts; it retains its own profile. No expected assertion values are used to construct workflow input.

Fresh resource allocation derives database/principal/directory names from actual accepted run/generation/request/infrastructure identities. Only the scoped PG credential JSON enters the cleared worker environment. No broker, NATS or native feed profile is admitted here.

Before launch, the independent readonly observer must complete the financial baseline. Finalization verifies actual worker identity/join, physical evidence pins, source and read-model data and an unchanged financial fingerprint. Permitted strategy audit growth is distinct from financial effects; unknown rows do not become empty financial state. Genuine raw worker receipts, actual source/readmodels and effect proof are preserved outside mutable directories before archive/decode/drop. Case and administrative cleanup budgets are independent and finite. Sampled resource scope includes authenticated PG descendants, helpers, controller and worker; it is not an instantaneous OS cap.

A technically completed controller execution is not decision acceptance. The report deliberately retains DecisionAcceptanceQualified=false and ExpectedAssertionsPending=true until independent SP10 assertions qualify the stored actual results. RiskApproved/collected intent never means an order was submitted. Existing financial recovery is not replaced, no strategy replay is supported, and unresolved effects/resources remain preserved.

Build with `-p:UseSnapshotContracts=true -p:BuildProjectReferences=false` after the worker reference closure is frozen. Copy exact frozen shared libraries when packaging; do not rebuild dependencies implicitly. Do not run the source output as an accepted package.
