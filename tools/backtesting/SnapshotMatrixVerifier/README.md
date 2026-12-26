# Independent SP10 decision/stateful matrix verifier

This separate post-run tool preserves the sealed first MorningBull `SnapshotOpeningVerifier`. It has no controller/worker/evaluator invocation path and opens no database.

```powershell
dotnet tools/backtesting/SnapshotMatrixVerifier/bin/Debug/net11.0/SnapshotMatrixVerifier.dll --verify <pinned-matrix-inputs.json> <new-result.json>
```

Manifest schema: `IFM.SP10.MatrixVerificationInputs.v1`. These properties are exact immutable WorkerPinnedFile values (Path, Bytes, lower-case Sha256): Case, Expected, BaselineObservation, FinalObservation, EffectAudit, WorkerExit, PhysicalObservations, ControllerEvidence, ProcessExit, Scenario, Deliveries. PreparedEnvelopes is an array of exact retained envelope pins, empty when none expected. Use actual controller-preserved files, including `actual-snapshot-scenario-deliveries.json`. Each evidence input is bounded128MiB, aggregate256MiB; Case remains32MiB, EffectAudit64KiB, and up to128 prepared envelopes remain1MiB each. The full metadata roster is checked before any evidence reads; each actual read checks exact length and SHA, with no cropping. Output must be new.

Expected schema: `IFM.SP10.SnapshotMatrixExpected.v1`, with caseSha256, scope, groups and prepared. Expectations are independently authored before invocation and supplied only to this verifier afterward:

- A group has groupId, four targets and resolution. Groups follow chronological first delivery. Identical duplicate scenario deliveries do not add an expected group.
- A target has target and five literal operators (operator, executionStatus, decision, reasonCode). Healthy unavailable/no-trade decisions remain Evaluated; Failed cannot be accepted by changing expected tuples.
- Resolution has outcomeCode, ordered eligible/unknown/finalSelected arrays, consumption entries (target, disposition, opportunityAlias). Waiting has no claim. Repeated aliases require the original actual opportunity key and original claim receipt, followed by AlreadyConsumed/AlreadyClosed. A second claim cannot reopen the opportunity, nor can another alias hide its reuse.
- Prepared expectations name groupId, target, direction (+1/-1), units and numeric decimal brokerLimit.

The tool checks exact canonical snapshot/prior/final chains, all4targets and20unique decisions per unique group, literal operator outcomes, group resolution, one-shot sequencing, collected risk-envelope parity/economics, independent financial absence, actual scenario/controller completion and authenticated zero OS exit. Actual deliveries/physical counters must distinguish evaluated versus suppressed groups; duplicates may add no source/operator/collector evidence. Every declared required source event must actually exist.

Exit0 means decision/sequence acceptance; exit2 retains failed checks. Fills, broker submission, financial authority, position close and PnL remain NotExecuted/NotQualified. Controlled verifier tests do not substitute for Root's actual owned invocations. Frozen worker-v2 and frozen CaseResources references are used; no shared project is built. The initial MorningBull verifier and its seal are unchanged.

V3 explicitly accepts the actual camelCase controller root contract (`schema`, `executionCompleted`, `financialLifecycleExecuted`) and rejects wrong/PascalCase/conflicting aliases. Worker protocol JSON retains its own original casing.
For the sealed AF Bear supplement, provide all three optional manifest pins: BoundaryOracle=boundary-expected-fields.json, BoundaryCoverage=that case coverage.json, BoundarySourceReceipt=source-receipt.json (SHA a9053c111e8954c8b39510d5afd455be57620e3889d971dbe6b7b92f02d6e51d). They are required for supplemental CaseIds. The original source seal must bind exact raw case/expected/oracle/coverage pins. Additional checks retain the original extension/window across15:00, reject a promoted later selection, and verify actual composed validity after the explicit second-window capture and no later than its own window end. These are post-run assertions; no oracle is sent to runtime.
