# Morning Bull immutable opening data author

This tool references frozen worker-v2 DLL paths only, with no project references. It never constructs or invokes a workflow, evaluator, broker, financial actor or source service.

Data-only call graph: Program -> SnapshotSemanticFixture.Inputs -> SnapshotAdapterFixture.Input (Configuration, Market, Native field construction) -> SnapshotRiskFixture.ForSnapshot (policy encoding and explicit authored capacity observations). Native.Selected is excluded. Dummy RiskUnitResult, RiskSizingModel.Requirements and margin-quote calls were removed from the copied risk helper. Parameter/recipe contract validation and canonical hashing remain input operations.

Original SP02 windows, trigger/DC/prior context, per-strategy economic facts and opening prices are compared unchanged. All four targets retain the same original signal quotes. Supplied configuration, calendar/feed/indicator/protection/capability/funding observations are explicitly SyntheticControlled. Market/construction owner hashes and MVIDs come from frozen assemblies. Observed event/calculation/availability times cannot exceed the original knowledge cut; known schedule/effectivity boundaries may be later.

The author output contains no expected-assertion file and the executable never receives one. Independent SP02 expected JSON is copied separately into expected/ afterward; opening6002.25 and full-lifecycle398.00 remain unchanged. Case preparation implies no lifecycle, observed profitability or SP10 acceptance.

The case contains four immutable snapshots and one EvaluateSnapshotGroup scenario item. No Selected, Accepted or prior-stage success is injected. Bootstrap admission and actual shared-workflow/audit evidence remain required.

Required event coverage is the actual signal, pipeline-decision and finalization event types. The optional supporting SelectionGroupResolved event is NotProducedBySelectedProfile; canonical Trade Selection decisions embed full group state and drive its PostgreSQL projection. Embedded group state must never be counted as a separate emitted supporting event. A verifier must observe each declared required type directly.
