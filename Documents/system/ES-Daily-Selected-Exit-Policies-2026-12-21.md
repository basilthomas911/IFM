# Selected ES/Daily exit policies — 2026-12-21

## User decision

The user adopts Morning Bull's dual extension stop and retains Morning Bear DD1750. These are the selected research and new-engine targets. This decision supersedes the previous Morning Bull report's pending-selection status, without rewriting that historical report or its evidence. No application/live-policy activation is claimed by this decision record.

Morning Bull keeps the original full-threshold trail until the first upward overshoot extension. It then holds the position, freezes the completed-five-minute ATR14 available at the actual fill, and ratchets the active exit to `max(previous stop, cost-covered entry floor, current ITI extreme field - frozen ATR)`. Every actual ITI extreme-field update is eligible to move the anchor; raw highs alone are not. The cost-covered floor is the minimum tradable ticks covering the applicable round-trip cost model, including commissions. Three ticks is the historical $29.50/$29.48 model's result, not a universal constant. Retain the normal session cutoff and per-raw-observation stop checks.

Morning Bear keeps the original signal-time ATR>=10 gate and uses $1,750 peak-marked-P&L drawdown per one ES (35-point equivalent), with the existing initial-zero/opening-cost convention, native extension and session cutoff. This is not fixed loss from entry. Future quantity changes must preserve per-contract stop behavior, rather than silently tightening the entire multi-contract cash budget.

## Selected research reference

The exact qualified reference is `.artifacts/morning-bull-dual-extension-entry-atr-v3/portfolio-accepted.json`, variant `Dual`, with Morning Bear DD1750. It retains428 trade identities and reports net $19,149.50 / $27,789.06 over December2024-November2025 and December2025-November2026, respectively; total $46,938.56. Full-period portfolio drawdown is $6,012.50. The previously reported worsening newer-year drawdown and wider annual profit gap remain part of this selection's evidence. There is no claim of five-year stability or executable compounded sizing.

Keep the original DD2000/first-extension 428-trade reference, the DD1750-only control and every intermediate comparison immutable. Original legacy-parity expectations are not replaced with the new selected exits' outcomes. Selected-policy regression expectations require a separately identified fixture/reference; expected outcomes remain outside runtime inputs.

## B3 handoff and compatibility

Resume B3 minimum nontrading financial invocation/readiness. Development and financial lifecycle tests remain stopped. DR1 and SB1 are frozen. Actual strategy evaluation, order submission, entry/exit tapes and lifecycle execution remain disallowed.

The candidate code/package inventory must distinguish these selected policies from the legacy compiled monitor: recording selection does not itself change a monitor, published parameters or a sealed package. Verify typed policy binding, actual-fill ATR/cost input and complete ITI extreme-field transport before claiming readiness for these exits. Preserve legacy ABI, historical checkpoints, financial ownership/risk/protection and existing independent oracles. Do not silently change the Morning Bull profitable fixture's exit/financial assertions to accommodate a new policy.

Infrastructure-only startup evidence may be reported separately with its exact policy/package scope. It must not be described as selected-policy lifecycle readiness while a required policy input or adapter remains absent. B4 financial lifecycle release remains a separate explicit user gate.

## Preservation and current status

Only this new decision document and a pinned selection receipt are created here. Application policy enablement and selected-policy candidate compatibility remain subject to implementation/verification. No original research result, application source/package/configuration, service, database, DR1 or SB1 is modified by this record. Overall accepted implementation packages remain13/20 (65%).

Machine-readable selection and exact source pins: `C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/selected-exit-policies-2026-12-21-v1/selection.json`.
