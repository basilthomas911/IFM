# Morning Bull losing full lifecycle

`MorningBullLoss.SingleActor.v1` uses the same single-actor preparation, funding, published policy, broker, accounting and reconciliation paths as the verified profitable case. It adds a named harness qualification case; the application strategy rules are unchanged.

Worker completion checks the named case's expected P&L sign and normal exit: positive/native extension for profit, negative/trailing stop for loss. Zero P&L, a different exit or an unknown case cannot qualify. Reconciled single opening/closing trade counts, Morning Bull policy and grant retirement remain mandatory before subscription/projector completion.

`Prepare-MorningBullLossQualification.py` freezes the existing controlled trailing-stop market branch against the passed profitable recipe. It verifies dependencies and requires byte equality for every original market record before 09:33:01 Eastern, including the actual opening quote/fill interval. It retains the profit case's warm-up, definitions, calendar, replay engine, costs, financial recipe and pinned prepared-history fixture. Only the post-entry market path, replay end and qualification case name change. The source is explicitly synthetic, not a historical profitability sample.

The frozen case expects a long opening fill at 6002.25 and a native trailing-stop closing fill at 5992.25: -$500 gross, $2 total commissions, -$502 net and $49,498 final cash from $50,000. Closing must occur near 09:34 during replay and before the 09:35 EOF. A protection, flatten or forced EOF exit cannot satisfy the losing happy lifecycle.

Run through `Verify-IFMBacktestingRun.ps1` with explicit initial capital and required policy `ES.Daily.MorningBull.GuardedEntry.v1`. Collect full originals, including owned PostgreSQL and durable journals, before another Start can reset the stores. `Verify-MorningBullLossQualification.py` validates the standard joined run, original source hashes, exactly two single-actor acceptances and matching broker orders/fills/fees, the expected native stop, exact loss/cash, flat exposure, retired grant and reconciliation. The common profitable verifier retains its positive-P&L/native-extension requirements.

The loss preset pins the same history fixture as the profitable qualification. Worker startup must prove 133 verified cache hits, zero recalculations and fresh run-scoped history/calibration identities. Its pre-funding receipt must show $50,000, zero orders/positions/prior submission identities and no prior financial book. Actual collected database/principal and grant/operation identities must also differ from the earlier profitable run.

The changes for this case are confined to harness case recognition, file-only preparation and acceptance verification. Calculation/application assemblies remain unchanged, allowing prepared-history reuse without cold preparation. The normal financial durability, source/projector, subscription and joined-shutdown checks remain mandatory.
