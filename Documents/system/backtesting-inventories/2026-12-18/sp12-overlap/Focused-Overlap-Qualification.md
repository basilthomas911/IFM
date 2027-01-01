# Morning/afternoon overlap component qualification

Qualified on 2026-12-19 in the isolated snapshot candidate. DR1 and SB1 were not modified. Development and full application lifecycle tests remained stopped.

The focused regression covers Morning Bull and Morning Bear against both Afternoon Bull Fade and Afternoon Bear Extension, using the real single actor and in-memory emulator. Each case rejects an afternoon opening while the morning opening is pending (`PendingOrUnresolvedSubmission`) and after its fill is adopted (`OneContractCapacityExceeded`). Rejection changes no order, exposure, cash, journal, identity consumption or actor revision. The original morning trade ID and position generation then close correctly, leaving both broker and actor flat, with exactly two filled orders and two commissions.

All 23 `EsDailySingleActorRuntimeTests` passed, including the four new overlap rows, with zero skips. No production code changed. Test source: `TomasAI.IFM.Domain.Portfolio.UnitTests/Execution/EsDailySingleActorRuntimeTests.Overlap.cs`; the existing test class was made partial. The fixture supplies authority/risk vectors and explicitly adopts exposure; it does not prove scheduler timing, PostgreSQL financial durability, full snapshot workflow integration or concurrent strategy ownership.

Candidate evidence root: `C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/`.

* `.artifacts/sp12/morning-afternoon-overlap-components-v1/manifest.json`, SHA256 `b2b99f58f0286bfeb6ba6811f8f679b0020b96115fb1d777284578f2e2ebf5e7`.
* `.artifacts/sp12/test-results/single-actor-overlap-and-existing-runtime-v2.trx`, SHA256 `7a6a7d73f4b94a51573319c9345b00e109fdc4f1f0b5e6c5032d20c5b3576876`.

Root independently checked all seven pinned source/binary/TRX files against the component manifest. The initial failed draft TRX is retained; its assertion used a nonexistent journal label `Fill` instead of the emulator's actual `Execution` label. Final qualification is tied to the passing receipt and consumed binaries, not that draft.

The lifecycle package must explicitly qualify or compatibly reuse this regression at SP13r. This focused evidence does not close SP12 or SP13, and does not change the 11/20 completed-package count.
