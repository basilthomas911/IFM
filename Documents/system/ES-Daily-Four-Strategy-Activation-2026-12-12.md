# Four-strategy ES/Daily Development activation — 12 December 2026

## Scope

Publish and assign MorningBull, MorningBear, AfternoonBullFade and AfternoonBearExtension for emulator trading in Development. Backtesting stays on hold. No paid historical requests or live orders are part of this operation.

## Committed publication

- Root parameter set `a71748f1-6b99-484a-be10-66fc076a3c1f`, version 2; enabled assignment revision 2.
- Deployment `45cc1b38-2ab5-3f03-1554-fe6d5b710a1b`; session `2026-12-14/ES20261218/RawWithInitialBarCalibration.v1`.
- Four immutable execution graphs at version 2. Existing version-1 publications and historical events remain retained.
- MorningBear retains minimum causal signal ATR 10 and USD 2,000 peak-to-current marked-P&L trailing drawdown. Other signal rules are unchanged.
- Activation is not capture-only and has complete source inputs, a genuine June–November guard history and five prior eligible completed sessions. Ineligible historical sessions remain visible rather than being fabricated or reclassified.
- Stop-based execution risk schema 2 uses the existing 1% per-trade fraction, USD 10 round-trip commission allowance and four execution-allowance ticks. Existing portfolio/fund capital and dollar ceilings must remain unchanged.
- Version-2 intraday ES construction permits 1–120 days to expiry, accommodating both the December expiry approaching next week and a newly rolled quarterly contract; version 1 retains its original limits.

## Compatibility fixes required during activation

1. Existing ConfigurationDb instances needed an additive, idempotent `has_morning_bear` column migration. The integration regression preserves old payload hashes and workflow references and verifies both legacy and new values.
2. Execution catalog version 2 must author against its exact existing predecessor; new MorningBear families must author with predecessor zero. Publication now uses each policy's actual version.
3. Development permission migration must recognize the exact known ES/Daily version upgrade and fourth family. It preserves existing per-family financial limits, rejects unrelated changes, duplicate permissions, unsupported versions and downgrades, and copies the existing Daily limit for the new family.
4. Weekend publication time is bounded by the actual authoring time. An interrupted first publication already committed a 09:30 Eastern effective boundary on 12 December; resume preserved that immutable boundary for the complete graph. Final startup verification must run after that time without changing published history or bypassing effectiveness checks.
5. Rebuild the standalone Rust UI from the current typed contracts, because the previous packaged executable predates the morning-bearish contract additions. Keep the native market-data worker and storage ownership unchanged.

## Verification status

Final restart and health verification are pending the committed 09:30 Eastern effective boundary. Do not treat the earlier failed startup as trading-ready. The separately running isolated emulator regression suite does not trade in Development or start Backtesting.

Evidence directory: `.test-results/es-daily-four-strategy-activation-2026-12-12/`. Exact actor-query exports, original deployment request, health responses and test TRX files are retained there. Credentials and private launch configuration are not copied into this report.
