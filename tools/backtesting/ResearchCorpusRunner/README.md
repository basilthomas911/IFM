# Research corpus component

This executable runs the same four-target C# snapshot workflow using original chronological source records and a research-only execution model. Actual ITI events and genuine existing native price milestones are distinct, explicit triggers. Accepted trades, desired entry/exit rows and reference outcomes are never runtime inputs.

The entry path captures all four immutable snapshots before queue admission and uses the same shared bounded volatile serialized dispatcher as the normal entry path. Each queued callback completes the actual four-target workflow. Per-source timeline records identify capture, enqueue, dispatch and completion. No two entry batches overlap. The four strategy targets may still execute concurrently inside one batch.

For deterministic research, the runner waits for each current-row entry batch before advancing to the next logical raw record, preserving next-record fill semantics. That replay barrier is not a live-feed requirement. Source state and the exit kernel advance before capture on every original row, outside the entry dispatcher; independent blocked-entry exit tests exercise that separation. Normal financial intake must not await entry evaluation.

The authentic V3 supplement is pinned and loaded once before session loops. The existing Core projection binds all four strategy policies once per session. Original numbers and Draft review state are preserved. Definition availability is explicitly modeled from archived provider receive time; no original live publication receipt is claimed. There is no per-trigger definition I/O or expiry inference.

Each session has fresh source/evaluator/claim/trading state and $100,000 modeled capital. This is an independent daily simulation, not a continuous production-risk account. Rows without triggers still advance execution. Same-row prepared offers are combined after actual workflow completion; prior consumption comes only from actual earlier outcomes.

Outputs retain input/model/loaded-module pins, source epoch, full snapshots and all 20 operator decisions per group, source-kind metadata, entry-dispatch timeline, outcomes, health and summaries. Technical stops fail visibly with retained evidence. End of tape must be flat with no pending entry; no synthetic close is created. Existing output directories are refused and preserved.

The component starts no financial host, database, broker or development UI. It does not qualify an owned profile/Q12 or establish legacy parity merely by completing sessions. Full-corpus execution requires healthy bounded results and independent comparison. DR1, SB1 and legacy originals are preserved.

See RUN.md for preserved historical runs and the latest qualified command. Every build and run uses a new output directory; never rebuild accepted artifact directories.

