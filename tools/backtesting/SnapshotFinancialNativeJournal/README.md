# Observed native journal bridge

This component does not launch a process, start actors, admit a financial profile or certify financial readiness.

The owning runtime supplies one genuine native epoch to `ObservedNativeJournalEpoch` and passes that SAME decorator to the native dispatcher and the normal `IEsDailyOrderedSourceConsumer` registration. Actual normal publication routing creates the original `GenerateFuturesItiSignalCommand`; never rebuild that command from raw/ACK counters. The decorator records the actual Apply input/output, checks the original command against the published native trade, waits for actual committed original-source associations, and records an ACK receipt only after the underlying ACK returns successfully. Raw file ordinal, assigned native Apply sequence, published native trade ordinal and journal revision/ordinal are distinct coordinates.

`ActualNativeJournalWriter` calls the actual capture-only actor ingress and uses `EsDailyBoundedExitFrameCursor` to locate the original event ID/revision. Its supplied source owner must be genuinely activated. Missing origins, indicator receipts or native mappings are not invented. The parent owns real actor/native startup, the source session, immutable inputs, physical monitoring and the financial/clock/effect scope; component tests cannot satisfy those gates.

`HeldNativeFactCalibration` consumes an explicitly pinned **SyntheticControlled** input file. Its schema is:

```json
{"schema":"ES.Daily.NativeFactCalibrationInput.v1","classification":"SyntheticControlled","contract":"ES20261218","valueDate":"2026-11-04","originalSourceSha256":"<actual source file SHA256>","rows":[{"rawOrdinal":1407,"atr14":20}]}
```

The number above is only a schema example. The case author must derive the actual values and provenance independently from the declared frozen case inputs; do not infer a calibration from a passing result. Every required ORIGINAL raw ordinal needs an explicit finite positive ATR value. There is no latest-value or guessed-threshold fallback. The input receipt is persisted by the fact-only source journal and cannot change during that session. It is not a live indicator publication receipt; absent EMA/ATR event identities remain absent.

Caller-supplied finite row/byte limits are enforced before typed row allocation. The input handle prevents replacement while owned. Source writers, native frames and held inputs must be joined before disposal; an unconfirmed native frame is retained rather than silently abandoned. Parent reconciliation and existing financial recovery remain separate requirements. This does not introduce strategy replay or an outage-safe exit guarantee.

Current tests use controlled epoch/receipt ports plus real immutable input files. Actual native process/IPC, normal actor source persistence, financial handoff and full lifecycle remain unqualified until their separately owned integration runs pass.

Availability uses TIM03: native clock and publication/command observation times represent the ceiling 100 ns DateTime instant from ReplayInputMerge.ClockInstant. Original raw AvailableNs, EventNs and ReceiveNs remain unchanged; native trade event/receive fields retain their owning floor-to-ticks conversion. The bridge rejects a floored observation for a sub-tick available input. This is representation alignment, not timestamp rebasing or a new clock owner.
