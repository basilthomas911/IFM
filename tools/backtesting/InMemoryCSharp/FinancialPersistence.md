# Explicit financial source persistence dependency

This records the IM00 financial-component exception precisely; it does not loosen the snapshot/workflow input boundary.

The retained protection/source owner still commits its genuine journal and performs normal durable owner-state/idempotency reads. `EsDailySessionAdmission.SourceRejectionAsync` reads the current session; `EsDailySessionStateRepository.LoadStateAsync` reads the latest checkpoint before the normal command commit. These are measured component-persistence work, separate from order/fill/value-change recording.

The prepared journal cache removes bounded original-journal input reads for the journal writer, protection admission and exit cursor. It does not make all database activity disappear. Snapshot/workflow strategy-input lookup remains memory-only. Do not report source-owner persistence reads as zero or silently remove their guards.

Removing those owner-state reads would require another resident source-owner design. It is not claimed by this adapter. The required component work remains inside the physical case deadline and must be included in the financial timing and I/O report.
