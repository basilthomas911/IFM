# Independent research trade projection

`Prepare-ResearchTradeComparison.py <input.json> <NEW-output-directory>` creates inputs for the existing C# comparison CLI. It never runs a workflow, changes saved reference files, or obtains financial authority.

Input contract `ResearchTradeProjectionInput.v1` requires exact `{Path,Bytes,Sha256}` pins for `ReferenceTrades` (frozen combined `PlusMorningBear`), `ActualExecution` (actual `ResearchExecutionOutcome`), `ActualHealth`, `RawSource` (12-byte little-endian ns/int-quarter-price tuples), `OriginalAbsentEvidence` (qualified saved-candidate inventory) and `QualificationArtifact` (independent 428-trade baseline qualification). Required strings: `SessionDate`, `FuturesContract`, `SourceEpoch`.

The utility follows the qualification's pinned Invocation and verifies raw/reference membership in its original materialization roster. It verifies the exact qualified saved-candidate inventory. Every saved and actual trade is bound to the raw source by exact DC/signal/entry/exit row and ns, and exact entry/exit quarter-tick price. Saved row fields are already one-based; only direct physical array indexes require index+1. Duplicate timestamps are never resolved by proximity.

Output `comparison-input.json` can be passed to `ResearchLifecycleComparison.dll` with its printed SHA and a new report path. The projection includes available accepted-trade source, opportunity, execution, cost, trade and closed-cash fields. Logical target/trailing distance are numerical strategy values, not necessarily executable tick prices; they compare exactly unless an independently pinned diagnostic tolerance is supplied later. No tolerance is generated here.

This is an accepted-trade comparison subset. Full requested observable parity remains unqualified until available three-policy candidate Pressure/Accepted/Reason fields and selected-entry fractions are also compared. Original complete per-ITI snapshot/operator/instruction traces do not exist and full pipeline legacy parity must stay unqualified. Complete source coverage additionally requires actual TapeState CompleteFlat and tail row equal to the exact source-file row count. Missing or incomplete scope is never a successful full-session claim.

Focused pure fixture checks: `python tools/backtesting/ResearchTradeProjectionTests.py`. They include the actual C# comparison CLI roundtrip and negative time, price, ordinal, source-epoch, pin and incomplete-tape cases. These checks are not a research-corpus or financial lifecycle run.
