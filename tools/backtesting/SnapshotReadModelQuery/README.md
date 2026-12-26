# SP17 readonly snapshot presentation component

This isolated reusable C# component is the first SP17 implementation, before normal query wire and Rust UI integration. It consumes existing SP08 PostgreSQL read models. It contains no strategy evaluator, broker, mutation, connection creation or application startup.

`SnapshotReadonlyQuery.SessionAsync` delegates parent selection and pagination to the actual `EsDailySnapshotQueries.ForSessionAsync`. Its cursor is the existing opaque `evaluation_id` ascending order, not time order. `TriggerAsync` delegates to the existing trigger query and retains up to four genuinely observed target rows; an absent target is never fabricated. A fifth row is an error. The only added SQL reads the five persisted operator rows for an already scoped parent, with a sixth-row sentinel and declared byte lengths.

The caller must supply an owned read-only repeatable-read transaction (the existing `IPostgresEventTransaction.ExecuteReadOnlySnapshotAsync` seam at integration). Every delegated query receives a finite statement timeout and the whole operation receives a finite cancellation deadline. Defaults are 20 returned evaluations, 1 MiB per JSON/canonical value, 32 MiB encoded response, two seconds. Configuration itself has finite caps. The whole response rejects on overflow; there is no truncation. This does not newly qualify PostgreSQL driver allocation limits or row-level authorization.

`SnapshotReadModelMapper` validates snapshot identity/content hash, persisted operator canonical bytes/hash, exact ordered earlier operator references, denormalized operator links and finalization canonical references. All five operator slots are always represented. A missing row is `NotObserved`, never a synthetic No Trade. A later actual row whose earlier projection is absent is `ObservedPriorUnavailable`, preserving best effort recording semantics. Recording/finalization is a separate dimension, and source-head coverage remains `NotObserved` because this query has no authenticated actual committed-head observation.

Original signal-created nanoseconds, exchange event nanoseconds, original-created nanoseconds and clock domain remain distinct, lossless fields. No assignment, capture or processing time replaces an absent original time, and no `Unassigned` caption is generated. Domain-aware formatting belongs to the later UI wire adapter; raw nanoseconds and clock identity are retained here.

Actual `RiskApproved` is reported independently of financial effects. The component exposes only recorded financial receipts and the separately recorded handoff disposition; missing receipts remain `NotObserved`. It does not infer Submitted, Filled or Closed from green operators, aggregate text or a collector. Actual broker/financial receipt lookup and binding are later integration requirements.

Qualification uses frozen component references, controlled canonical persisted-row shapes and an exact offline extraction of four genuine read-model evaluations from the original accepted nonfinancial opening observation. No database, strategy, worker, Development or full lifecycle run is performed by these tests.

Remaining SP17 integration: promote/register the reviewed contract in the normal bounded query wire, authenticate scope/read-only transaction ownership, bind actual source projection progress and financial receipt queries, add Rust DTO/transport/rendering with all five explanations and original-time formatting, append status messages through the existing status history path, and independently bind declared ES/VX/Market Outlook chart sources. This component neither fabricates legacy accepted workflow views nor supplies chart data. No UI/native qualification is claimed.

Focused command:

```powershell
dotnet build tools/backtesting/SnapshotReadModelQuery/SnapshotReadModelQuery.csproj -p:BuildProjectReferences=false
dotnet test tools/backtesting/SnapshotReadModelQuery.UnitTests/SnapshotReadModelQuery.UnitTests.csproj --no-restore -p:BuildProjectReferences=false --logger 'trx;LogFileName=sp17-readonly-query-consumed-component.trx' --results-directory .artifacts/sp17/test-results
```
