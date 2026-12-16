# Remaining replay costs: journal tails, history handoffs and commit notifications

The preceding qualification still spent roughly 56 seconds inside the ES Daily monitor and 49–57 seconds importing prepared history. Three changes address repeated work without changing the case's market inputs, timer cadence, strategy or durability requirements.

## Shared application changes

`EsDailyExitFrameCursor` belongs to one session and source epoch. Each read queries one fresh committed database head, requesting only original source rows after the last completely validated cut. It disables indexed/legacy checkpoint substitution, verifies row versions through the captured head, and validates every new frame batch's session/epoch, previous ordinal/timestamp and contiguous frame ordinals. Missing rows, head regression, mismatched ownership or corrupt tails fail closed. A partially valid tail never advances the read position. Returned frame views are immutable, and a restart reconstructs the view from originals.

The owner uses that reader while protecting an open position, and indexes the verified contiguous frame sequence to locate the entry anchor and omit pre-entry frames from evaluation. It does not reuse a prior trade decision or financial result. Final replay evidence continues to perform an independent full original-journal read through the existing source store.

`EsDailyExecutionSourceBuffer.WaitForDurableAsync` replaces physical timer polling with notification after the complete existing commit scope returns. Cancellation affects the waiter rather than cancelling the writer. Transient writer retries remain supervised; stopping the writer wakes pending waiters. `EsDailyExecutionSession.FlushAsync` still rechecks the actor's moving revision fence, so another admitted command cannot make the drain return early. No commit, flush, transaction or financial acknowledgement is skipped.

Both changes are shared by Development and Backtesting. They are independent of the replay clock, and the normal Debug Development API is rebuilt for verification.

## Harness changes

`ReplayHistoryImportBatcher` starts at most eight independent historical-session import commands together. All requests are joined, including failures, before the group handoff is checked. Each group must appear in the freshly owned history definition before the next group starts. Calibration/publication/activation still require the complete prior-session roster. Ordinary import actors, completion events, projectors and newly allocated run-owned identities remain authoritative. No old history scope or financial book is copied.

The worker's existing monitor receipt now includes exit-journal head-query, source-row and frame counts. A bounded listener records the three existing intake activities (position routes, owner resolution, forwarding), and the meter observer also records existing PostgreSQL operation timings. These are physical diagnostics only, contain no identity tags or SQL parameters, and never govern business admission, replay advancement or settlement. Their overlapping measurements must not be summed as exclusive CPU or server-side time.

The original collector retains the added intake artifact. Verification must compare two complete profitable lifecycles with the preceding qualification, including exact frozen strategy/economic settings, equivalent history/features/guards, fresh trading state and actual original financial/subscription/projector evidence. The build remains Debug for an equivalent comparison. The existing broad calculation-assembly fingerprint requires one new history preparation for these binaries; both full repeats must then reuse that same prepared fixture with zero historical calculations.
