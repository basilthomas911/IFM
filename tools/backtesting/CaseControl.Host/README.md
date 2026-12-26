# Version-two administrative control host

This is the isolated host for the W03 control protocol. Without `NormalWorker` configuration it remains administrative only. With an explicitly pinned version-two normal package it uses `ProcessCaseControlWorkerBoundary`, retaining exact invocation/process identity, authenticated file commands, permanent admission seals and physical join evidence. It never provisions databases or fabricates financial grants; W04 must supply genuine fresh owned preparation before a normal worker can start.

```powershell
dotnet build tools/backtesting/CaseControl.Host/CaseControl.Host.csproj
dotnet tools/backtesting/CaseControl.Host/bin/Debug/net11.0/CaseControl.Host.dll inspect <explicit-config.json>
dotnet tools/backtesting/CaseControl.Host/bin/Debug/net11.0/CaseControl.Host.dll verify-case <explicit-config.json>
```

`inspect` reports legacy-catalog coverage without acquiring a controller owner or starting a server. `verify-case` additionally checks the pinned W02 case, schema and qualified resolutions, coverage and independent economic assertion gate. Neither reads market archives or recalculates history. Catalog construction performs no file reads; the coordinator resolves durable operation receipts before invoking preflight.

The configuration has explicit PascalCase fields: `Version=2`, absolute `NamespaceRoot`, `ControllerId`, `ExpectedOwnerEpoch`, loopback `Port`, pinned `LegacyInventory` and `CapabilityFile`, and `Cases`. Each file pin has `Path` and raw-byte `Sha256`. A case entry has `CaseSha256`, `CaseManifest`, `SchemaResolved`, `QualifiedResolved`, `CoverageReceipt` and `OracleAdmission`. Runtime configuration never enters the canonical submitted-case fingerprint. Optional `TrustedLegacyClosureAttestations` pins separate operator-approved closure evidence; no legacy terminal stage or inline exporter boolean alone grants reset permission.

Optional `NormalWorker` is a `NormalWorkerBackendConfiguration`: `Version=2`, `RuntimeStateRoot`, the dedicated 32-character `InfrastructureInstance`, `PreparedPlansDirectory`, explicit `Executable`, `Assembly` and `PackageManifest` pins (`Path`, `Bytes`, `Sha256`), and the exact `LegacyTrustSha256`. The package must declare `Version=2`, `ProtocolVersion=CaseWorkerEpochFence.v2`, `ExecutionMode=NormalApplication` and its actual `WorkerAssemblySha256`. The administrative host rejects a protocol-only package in this role.

`ConfigurationFiles` explicitly pins `Application` (`appsettings.json`) and `Development` (`appsettings.Development.json`) from the accepted normal reference. They live outside mutable grants and are held read-only by the worker. The isolated host uses those exact configuration bytes with owned runtime overrides; it does not discover configuration in the ambient checkout.

For an accepted run/generation, the backend preparation owner supplies `<PreparedPlansDirectory>/<run-id-N>-<generation>.json` containing the exact `WorkerV2LaunchPlan`. Its invocation uses the normal namespace derivation, a deterministic per-attempt worker token and the current controller's process/epoch. All paths and pins are checked before effects. Normal source/preset files must match the accepted W02 package's owned materialization and coverage receipts. The worker independently checks the normal invocation fingerprint, target registry, mutable owner marker and prepared runtime credential scope before application composition. An absent plan fails with `WORKER.PREPARATION.W04_OWNED_RESOURCES_REQUIRED`; reset remains `WORKER.RESET.W04_OWNER_REQUIRED` until W04 implements exact owned retirement. No placeholder layout may start: its unavailable zero-byte pins exist only to seal a never-prepared attempt.

`serve` is available for later deployment. It requires a private capability file and exclusive control-store ownership; it binds only the configured loopback port. It cannot bypass incomplete legacy coverage, unresolved legacy closure or absent owned preparation. No `serve` invocation was needed for the focused W03/W13 checks.

```powershell
dotnet tools/backtesting/CaseControl.Host/bin/Debug/net11.0/CaseControl.Host.dll create-capability <new-absolute-private-file>
dotnet tools/backtesting/CaseControl.Host/bin/Debug/net11.0/CaseControl.Host.dll serve <explicit-config.json>
```

Capability creation uses a new file restricted to the current Windows account and SYSTEM (owner-only permissions on Unix), prints no token and never overwrites an existing file. Capability values are runtime-only; do not place them in case data, exported evidence or source control. Host configuration is explicit; inherited application/environment configuration sources are cleared before serving.

The version-two API is `/api/backtesting/v2/status`, `/start`, `/stop`, `/reset` and `/recover`. Requests use exact camelCase properties; immutable version-two response/receipt fields use PascalCase and named enum values. Mutations require a loopback bearer capability with the corresponding scope. Authorization precedes body parsing; request bodies are bounded at 64 KiB and duplicate/unknown properties are rejected. Public routes cannot report worker completion, inject evidence or call the internal Advance operation.

Example submitted Start data:

```json
{
  "operationId": "11111111-1111-1111-1111-111111111111",
  "expectedRevision": 0,
  "submittedInputs": { "schemaVersion": 2, "caseSha256": "<qualified-raw-case-sha256>" }
}
```

Stop/reset/recovery requests contain `operationId`, `runId`, `generation` and `expectedRevision`. Identical retries resolve their immutable operation receipt before current revision or preparation checks. Query status for the current projection; a Stop receipt can remain `Stopping` after the same attempt has become terminal. Controller ownership epoch and trading generation are separate identities. Recovery reconciles/joins the same attempt; it never creates a replacement trading Start.

The private host driver advances only newly accepted attempts from its own epoch. It never resumes an interrupted old attempt. Completion observation reads the worker's immutable `normal-result.json`; it does not generate repeated durable polling commands or expose a public evidence-injection endpoint. Host shutdown first prevents new scheduling and commits Stop/finalization before disposing process handles and the controller lease. A cleanup timeout or unjoined process remains a failure requiring same-attempt recovery.

The old `/api/backtesting/start` route is retry-only. It computes the original fingerprint with the frozen normal implementation, returns an existing legacy receipt unchanged and never prepares or executes an unknown old request. Unsupported or incomplete legacy inventories fail closed.

`FreshAttemptRuntimeBindings` derives the existing normal namespace names from a newly accepted run/generation and reserves a new owner marker without provisioning resources. Existing mutable directories are rejected; preserved results and prior trading state are never copied as initialization. A reservation is not trading permission.

Worker integration component evidence does not establish W13a `BootstrapPackageReady`. Genuine W04 resource preparation, required W04/W05 contracts and W10a enforcing supervision must qualify that package before W06 startup. W07 financial acceptance, W13b final freezing and W11/W12 full lifecycle acceptance remain separate work. Development and full lifecycle tests stay stopped during this work.
