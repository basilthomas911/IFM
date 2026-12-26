# Offline normal audit verification

Use the frozen verifier apphost only after the owning wrapper and PostgreSQL stop finish:

`SnapshotNormalAuditVerifier.exe <true-admission.json> <exact-admission-SHA256> <actual-component-root> <NEW-report.json>`

It performs no strategy evaluation, host startup, network access, database connection or repair. A false report exits2. Do not treat a successful source-only component test as complete runtime acceptance.

Required actual files are the owner `normal-owner-execution.json`, wrapper `invocation.json`, the unique `runtime/preserved/<run>/preservation-manifest.json` and every original it pins (SQL baseline/final observations, source/read models, actual child evidence, launch/ready/OS-exit and final cut). It also requires owning backend `retired.observed.json`, the complete custom PostgreSQL dump and manifest, restore-decode readback receipt, and actual `postgres-stop-*.json`. All resource and run/generation associations must agree with the admitted source/package.

Root must additionally retain `normal-final-stop-verification.json` after actual OS inspection with schema `IFM.SP11b.NormalFinalOwnedStop.v1`, RunId, Generation, OwnerProcessId, ChildProcessId, OwnerAbsent=true, ChildAbsent=true, PostgresPortAbsent=true, NatsPortAbsent=true, OriginalClusterStarted=false and the actual InspectedUtc. This records external final absence independently of the child's own report.

Checks require all28 original source GUID/type/stream/revision/payload/encoded hashes, four immutable snapshots, twenty canonical operator results, four finalizations, one group and exact actual read-model row counts. Positive unique local EventVersion numbers may differ as explicitly reported physical storage metadata. The qualified SQL observer validates source/read-model content; the offline tool does not re-query a retired database. Parent/child outcomes, actual projector start/stop, clean join, original final cut, financial canary/effect proof, preservation pins, full dump readback and authenticated retirement must all pass. SQL statement count remains NotInstrumented.

The verifier uses explicit frozen v4 helper/codec references; those pure source-observation/contracts and success checks remain unchanged in the v5 async-lifetime fix. It does not use v4 hosting or disposal to execute anything. No original case, runtime role, oracle or failed invocation evidence is modified.
