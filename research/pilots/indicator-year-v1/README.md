# Full-year indicator comparison: frozen data policy

The manifest admits source candidates from November 3, 2025 through October 30, 2026. It freezes fitting through June 30, tuning in July–August and reserved validation in September–October. Parameters and transforms use fitting data only; tuning selects regularization; neither tuning nor validation is added to the fitting pool afterward.

The archive has prior strategy exposure. Reserved validation for this comparison is therefore not described as pristine fresh data. The metadata builder reads dates, contracts, original export proofs and timestamp coverage, not model outcomes or P&L.

`manifest.json` SHA-256 is `477ed83ee2e59fec82e1ad515fa305347b9a0b0bc8120dac333023c2807566a1`. It contains 257 admitted source candidates: 169 Fit, 44 Tune and 44 Validation. The available archive has 258 sessions; Good Friday April 3, 2026 is explicitly calendar-excluded because its last source trade precedes the 09:30 forecast opening. Nine other shortened sessions preserve the previously pinned 12:45 ET research cutoff; normal cutoff is 15:55 ET. These are research cutoffs, not assertions about the exact exchange closing minute.

Expected archive hashes are frozen from original export proofs. Actual hashes, row identity and interval coverage must qualify in replay. The admitted candidates contain 118,608,135 declared ticks; full data qualification can reduce this count and must report the exact failures.

## October proof compatibility

October's 22 older proof files omit `contract`, `instrument` and `original_timestamps_preserved`. `normalized-proofs/` adds exactly those fields without changing existing keys. `compatibility.json` pins both original and normalized proof hashes. Contract/instrument identity comes from the original archive plan; original tick/clock preservation is supported by the prior confirmation export's per-date equality assertions and preparation source. Local facades reference the original CSV/warmup files. Nothing in the original archive is rewritten.

## Strict replay interval diagnostics

`gap-diagnostics.json` records timestamp-only checks and matching actual source hashes for these four initial failures:

| Date | Empty intervals before research cutoff | Location | Interpretation |
|---|---|---|---|
| 2025-11-27 | One 1-minute interval; no 5-minute interval | 12:36 ET, within the forecast window | The strict adapter cannot admit the empty trade minute. |
| 2025-11-28 | 645 1-minute and 129 5-minute intervals | Approximately 21:45 ET November 27 to 08:30 ET November 28, before forecast opening | A distinct exchange-halt case, not the normal daily break. |
| 2025-12-17 | One 1-minute interval; no 5-minute interval | 22:43 ET on the preceding evening | Thin expiration-week contract source; the timestamp gap alone does not establish a provider defect. |
| 2025-12-26 | One 1-minute interval; no 5-minute interval | 02:10 ET, before forecast opening | The strict adapter cannot admit the empty trade minute. |

An empty interval in a trades-only export does not by itself distinguish genuine no-trade activity from upstream missing records. These failures must be described as **not admitted by the legacy strict replay**, not automatically as corrupted data.

CME's [November 28 derivatives-halt notice](https://www.cmegroup.com/market-data/cme-group-benchmark-administration/files/28-november-2025-cme-group-intraday-indices-cvol-and-petroleum.pdf) confirms that a halt affected price discovery that day. The exact observed gap timestamps come from the frozen trade source. This was not a scheduled holiday closure.

For this study the parent chose the initial strict, outcome-blind interval policy. There is no silent segmentation or OHLC filling. A future segmentation/rewarm policy would need its own explicit research amendment, active-wave censoring and readiness validation; it must not be introduced after seeing which outcomes are favorable. Existing indicator readiness losses after holiday gaps remain visible.

`freeze.json`, `inventory.json`, `compatibility.json`, and the diagnostic files are evidence. The diagnostics do not alter the frozen session dates, split or selection policy.
