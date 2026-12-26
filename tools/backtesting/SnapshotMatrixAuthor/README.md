# Synthetic supplied-snapshot matrix author

`author_inputs.py` reads the unchanged independent SP02-derived opening v3 and the frozen v2 effect-policy files. It authors explicit controlled native, market, calendar, configuration, H2 and scoped-capacity observations. It never reads expected assertions, loads an evaluator, calculates a strategy decision, fetches history, accesses a database, or creates a broker/host. New output directories are mandatory; existing cases are never overwritten.

`author_expected.py` is a separate pass which reads the sealed independent design templates and binds only the already-authored raw case hashes and canonical group identities. It cannot change case inputs. Its expected broker prices are exact quarter increments from the independent midpoint-to-natural/floor-twice formula, represented as JSON decimal numbers for the separate verifier. Full-lifecycle fill/PnL expectations are not part of these entry-only cases.

`verify_inputs.py` checks the whole authored data graph: exact numeric representation, original cuts and source ordinals, native absence watermarks, canonical IDs/hashes, external configuration pins/effectivity, calendar policy/freshness, complete H2 family identities/counts and both Afternoon Bear windows. These repeated structural assertions are not strategy tests or performance claims.

`ContractSeal` is an isolated technical DTO/canonical utility. Every reference uses an explicit frozen-v2 path; there are no project references. It uses only contract/schema/identity/serialization and captured-input codec operations, never Assess/Evaluate or financial services. The receipt records actual canonical/source-JSON/normal DTO-wire lengths. Its 166 selected frozen output copies are checked against their exact HintPaths, including RID-specific SqlClient, rather than guessing by basename.

Input corrections discovered during source review are explicit:

- Native extension is strictly beyond full T (`EsDailyOriginalAsymmetricCompute.IsOvershoot`); authored positive trades are6010.25 and5984.75. The independently priced broker limits remain6010 and5984.75. No observed output was used to select these observations.
- Earlier lower crossings remain at1405 when the chosen half/extension first occurs1407; waiting only declares genuinely unobserved events absent. Later signals retain the original tuple and DC, not a new opportunity.
- Calendar/session receipts use each actual verification cut and the declared calendar policy version. End-boundary signals receive one second later so that completed five-minute indicators are already available. Signal creation itself remains at the end-exclusive boundary.
- Afternoon Bear explicitly supplies both13:30–15:00 and15:00–15:45 windows. Its outside-window case uses15:45. The positive sequence is in the first window; this matrix alone does not qualify cross-window or second-window positive behavior.
- Each afternoon H2 family has five explicitly authored complete session IDs, five resolved/two failed observations and severity0.4, all completed before the test date. Morning Bear has no H2/guard/pressure dependency. These are synthetic decision-profile inputs, not authentic training/history producer evidence.

The final cases contain20 unique groups/80 snapshots across12 cases, plus four explicit duplicate deliveries. The separate verifier checks400 expected terminal records for unique groups; duplicates create none. A fresh-run repeat uses the same immutable inputs with a new owned run/resource namespace. No strategy restart/replay is allowed. Actual execution, no-fallback audit, collector truth, SQL drain/finalization and retirement remain Root-admitted integration gates. Worker support for a duplicate delivery's `DuplicateGroupNotDispatched` disposition must be qualified before sequence execution.

Original SP02 fixtures and oracle remain byte-identical. All new inputs state SyntheticControlled, Paper.Synthetic and nonexecuting effect policies; no financial grant/Accepted/prior successful operator output is injected.
