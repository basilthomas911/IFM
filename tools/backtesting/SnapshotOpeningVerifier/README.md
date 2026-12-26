# SP10 opening decision verifier

Run only after the owned controller has finished, joined and preserved the actual observations:

```powershell
dotnet tools/backtesting/SnapshotOpeningVerifier/bin/Debug/net11.0/SnapshotOpeningVerifier.dll --verify <immutable-verification-inputs.json> <new-result.json>
```

The input manifest has schema `IFM.SP10.OpeningVerificationInputs.v1`. Each remaining property is a genuine `WorkerPinnedFile` (`Path`, `Bytes`, lower-case `Sha256`):

- `Case`: immutable v3 Morning Bull opening case (raw file SHA `96a2f03ab7580b6890c2afec69b9fc770761fdeb7512cfed36ced2c5343319d7`; separately verified logical ContentHash `7ccf076197b878cb27d780135e423b9b4dfbfa5bf870f8844fc49c979d021c94`).
- `IndependentOracle`: preserved SP02 `morning-bull-profit.expected.json`, SHA `0b461918355f78d807718617125b572ede91c9ad9be50fddfadf2e1bea21afef`.
- `BaselineObservation`, `FinalObservation`: retained `actual-database-baseline.json`, `actual-database-observation.json`.
- `EffectAudit`: retained `actual-effect-proof.json`.
- `WorkerExit`, `PhysicalObservations`: retained raw `actual-worker-exit.json`, `actual-worker-physical.json`.
- `ControllerEvidence`: actual completed controller execution evidence.
- `PreparedEnvelope`: exact retained `prepared-<sha256>.risk-v1` bytes from the nonexecuting collector.
- `ProcessExit`: actual retained `actual-controller-process-exit.json` (authenticated OS process exit, separately checked against canonical worker identity).
- `Scenario`: retained actual `snapshot-scenario-result.json` (use preservation filename if renamed).

The verifier reads at most 32 MiB per pinned input (prepared envelope at most 1 MiB); no database connection, evaluator, workflow, broker, writer or runtime input injection is used. Expected assertions are never passed to the controller/worker. A new output file is mandatory. Exit 0 means opening decision acceptance, exit 2 means acceptance failed. Both preserve actual inputs and the verdict.

Independent expectations are Morning Bull `Eligible / Eligible / Selected / Composed / RiskApproved`, Long one ES20261218 contract at 6002.25. Morning Bear shares the active morning window and stops on `NotEligible / RD.WAVE_DIRECTION`; both afternoon targets stop on `NotApplicable / RD.OUTSIDE_ENTRY_WINDOW`. All remaining stages retain their owning dependency explanation. Exactly four targets and twenty unique ordered operator results, canonical prior/final chains, group resolution/one-shot claim, collected actual five-result envelope, independent no-financial-mutation proof, scenario completion and actual zero process exit are required.

This accepts an opening decision only. A collected risk proposal is not financial authority or a submitted trade. Fills, position close, financial durability and the $398 oracle lifecycle outcome are explicitly not executed/not qualified by this profile. The actual integrated run must still be executed and independently verified; the component tests use controlled evidence and do not qualify SP10 by themselves.

V3 checks the actual controller root contract using explicit camelCase schema/executionCompleted/financialLifecycleExecuted fields, rejects PascalCase or conflicting aliases, and leaves worker protocol field names unchanged. Its genuine-header regression is pinned to the completed V8 controller evidence; no application rerun is needed.
