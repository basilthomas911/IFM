# Post-run preserved-source comparison

This tool reads files only. It cannot run a workflow, connect to PostgreSQL, submit a trade or supply expectations to a producer. Build references are fixed to the separately prepared V13 research-preservation worker owners. The actual query receipt remains distinct from the controller's independent repeatable-read source observation.

Invoke the frozen `ResearchAuditOffline.dll` with three arguments: an input-manifest path, its SHA256, and a new output path. The manifest uses `SP15.ResearchOfflineInputs.v1` and contains `subject` (actual run, generation, group, producer/profile/package hashes) plus `actualReadback`, `independentAdminObservation`, `case`, and `assertions` pins. Each pin is `{path,bytes,sha256}`. Root must construct these pins from the actual preserved originals after execution; no input manifest asserts that a run happened.

The readback is `actual-research-audit-<declared group SHA>.json`. Comparison requires a complete source/admin observation, no financial effects, the exact case and twenty unique five-stage records. Every actual query decision must link to the independent original event GUID, stream/revision and payload SHA, and the committed payload's canonical result and original snapshot. `HistoricalAuditedAssertions.Compare` then checks the sixteen independent Raw12/CSV field expectations and exact subject/evidence links. Missing evidence cannot be interpreted as No Trade or a passing strategy decision.

An exact result qualifies only those preserved price/time/ordinal/size fields. Modeled native availability and calibration are separately declared in the source recipe. Complete original per-ITI legacy decisions are unavailable for this sample, so legacy strategy/execution/cost/PnL parity remains `NotQualifiedForScope`. Native and financial parity remain false. Root's separate resource, controller outcome, archive and retirement verification is still required.

The twelve guard tests use controlled audit-shaped records without invoking an evaluator or database; their success does not assert actual persistence.
