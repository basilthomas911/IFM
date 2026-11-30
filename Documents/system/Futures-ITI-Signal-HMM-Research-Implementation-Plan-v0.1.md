# Futures ITI Signal HMM — Dynamic Wave Probability Research Plan

Version 0.9 · 2026-11-29 · Revised R0–R5 Not started; documentation only

## 1. Governing documents and completed baseline

Implement [design v0.14](Futures-ITI-Signal-HMM-Design-v0.1.md), SHA-256 `ccff764dd748a4f7ee3efe22cc0cc1971c4bab739a6eb089d6a69e7d263b829d`, and [specification v0.7](Futures-ITI-Signal-HMM-Research-Specification-v0.1.md), SHA-256 `a0e16b878a753fc3e1f832095a627d20e55998a2788c71f0966eba50dea645ec`. Their exact contracts take precedence over phase summaries. Resolve any discrepancy before coding. This request updates documents only; no revised implementation, test run or training has occurred.

C0–C4 remain completed historical work, not stages to repeat blindly. Preserve [baseline plan v0.7](Futures-ITI-Signal-HMM-Research-Baseline-C0-C4/Plan-v0.7.md), its [design](Futures-ITI-Signal-HMM-Research-Baseline-C0-C4/Design-v0.12.md), [specification](Futures-ITI-Signal-HMM-Research-Baseline-C0-C4/Specification-v0.5.md), fitted artifacts and reports:

| Completed milestone | Evidence |
|---|---|
| C0 emission/forward | [C0 verification](Futures-ITI-Signal-HMM-C0-Verification-v0.1.md): independent numerical fixtures. |
| C1 backward/EM | [C1 verification](Futures-ITI-Signal-HMM-C1-Verification-v0.1.md): independent expected counts and frozen held-out synthetic learning. |
| C2 replay, C3 heads, C4 evaluation | [C2–C4 verification](Futures-ITI-Signal-HMM-C2-C4-Verification-v0.1.md): combined 92 tests, 27 byte-identical JSON outputs across two complete runs. |

Historical technical completion did not demonstrate market advantage. Narrow probabilities reflect limited boundary support, strong shrinkage, DC-only selection and an additive head without endpoint geometry; relative contributions require revised tests rather than a blanket claim that HMM is incapable. Existing November 3–25, 2025 evidence is inspected development data. Preserve the old conclusions/hashes; do not rerun with new rules and call the old test fresh.

Local research files and pure calculations only. No actors, NATS/database changes, Rust UI, CI, orders, fills, development financial writes, production deployment or economic backtest. The extended P0–P10 plans remain deferred. Numerical correctness, dynamic probability usefulness and incremental HMM value are separate outcomes.

## 2. Dependency and evidence map

Test IDs refer to the design/specification contracts: R-T01 clocks/sampling; R-T02 data/folds; R-T03 geometry/fitting; R-T04 weighting/selection; R-T05 independent probability oracles; R-T06 contribution/wave reports; R-T07 reproducibility/claims. Slash notation below lists members of that same test family, not additional tests.

| Phase | Depends on | Main deliverable | Tests | Status |
|---|---|---|---|---|
| R0 | Historical C0–C4 | Baseline/inspection registry and frozen revised contracts | R-T01/02/07 contract fixtures | Not started |
| R1 | R0 | Two clocks, causal snapshot union, qualified data and forward folds | R-T01/02; retained replay tests | Not started |
| R2 | R1 | Phase weighting, constrained geometry heads, complete bank and joint selection | R-T03/04; retained engine/head tests | Not started |
| R3 | R2 for fitted diagnostics | Independent probability oracles, sensitivity and development contribution analysis | R-T05/06 | Not started |
| R4 | R1–R3, qualifying unseen data | Frozen fresh evaluation, full-wave reports and separate claims | R-T02/04/06/07 | Not started |
| R5 | R0–R4 | Independent audit, isolated reproducibility and closure | R-T01–07 plus retained core suite | Not started |

Independent oracle mathematics in R3 can proceed after R0 alongside R1/R2. Missing external unseen data blocks the fresh-evaluation portion of R4, not unrelated mathematics or development diagnostics. Poor predictions, a flat winning model or finishing a phase are not blockers. Once implementation is separately authorized, continue through authorized dependent work until complete or a concrete blocker is documented; never manufacture positive findings to close a stage.

## 3. R0 — preserve evidence and freeze experiment contracts

**Requirements:** RC-01, RC-11–12, RC-16–21. **Deliverables:** immutable baseline hashes, code/model provenance, inspection registry listing exposed periods and prior reuse; version-2 schemas and the experiment manifest. Freeze SnapshotClock/v2, PhaseBalanced/v2, RealTick/v1, design 9.4 conclusion/failure rules, feature order, model bank/grid, comparison cohorts, forward-fold policy, final refit recipe, metrics/ties and date-selection rules before fresh access. Preserve K=3,D=7 and SyntheticLearning/v1 without redesigning the proven engine.

**Tests/validation:** independently inspect old versus revised contracts; pin source-order/terminal/no-event-stop examples; specify no duplicate HMM update and current-versus-last-emission provenance. Registry fixtures reject an inspected period labelled fresh. Artifact versions cannot silently mix. Review native up/down first-extension and carried-stop semantics against source.

**Gate:** precise manifests/contracts and trace schemas agreed and machine-verifiable; baseline intact. Missing future data availability can be recorded here without blocking contract work. No requirement to prepare production infrastructure.

## 4. R1 — qualify data and observe probabilities throughout waves

**Requirements:** RC-02–03, RC-11, RC-13, RC-17–18, RC-20–21, RC-23. **Deliverables:** qualified real-tick replay with event-clock alpha and tick-clock outcome inputs. Use completed 5-minute ATR14/EMA20,50,200 and 1-minute OHLC ADX14/DI, readiness and causal availability. Do not add EMA slope. Hold HMM alpha between genuine events; update the head with current indicators/geometry. Resolve the old wave before scoring, including stops with no native event. Permit a genuine new DC on the same source tick to start its own input-ready forecast after the single HMM update; retain separate old-terminal/new-wave roles and obey session cutoff.

Generate the source-row-deduplicated union of genuine initial/preterminal events, first real tick per UTC one-second bucket, and first per-wave target/stop entries into <=one/two ticks and <=0.10/0.25 locked δ. Store every sample reason. No fabricated tick, forecast for a resolved wave, hindsight last-before-exit sample or imaginary band crossing. Implement RealTick/v1 audit for all admitted validation/test waves, including ticks outside the snapshot union: w=1 per real ready preterminal source-row/wave score, without wave/cell renormalization. Stream exact per-session metric/bin sums and per-wave ranges where necessary; retain selected full traces. This audits the real forecast clock separately from research-weighted training, not just four example waves.

Inventory complete sessions/waves, classes, weights, phase/distance, direction, EMA/ADX cohorts, latch/time and missing/skipped regions. Plan >=1,000 resolved head-fit waves across >=20 sessions and >=100 of each outcome overall; each directional <=0.10δ boundary-support claim targets >=50 distinct waves across >=10 sessions. Count absolute tick bands separately. These targets are research support labels, not implementation prerequisites or guarantees.

Lock at least three forward folds with earlier HMM training, later head training and later disjoint validation. Purge by whole wave and label availability; no cross-fold future transforms. Predeclare final earlier HMM prefix and later head pool with fixed matching state identity. Choose unseen test dates by availability before outcome inspection, target 20 complete sessions; never extend until favorable or sufficiently populated.

**Tests/validation:** R-T01/02 plus retained replay tests: genuine event exactly once, price-only alpha holds, old-wave terminal/new-DC same-tick ordering and distinct roles, same-time source rows, bucket/union dedup, gaps/skipped bands, initialization exclusion, indicator availability and future mutation. Fold/inspection/refit fixtures prove no leakage. Independently count a small complete source segment.

**Gate:** deterministic valid replay, support inventory and manifests. Below-target development proceeds as ExploratoryOnly, affected claims InsufficientSupport. No qualifying new test period is UnseenDataUnavailable; continue other independent work.

## 5. R2 — fit useful candidates without forcing useful-looking probabilities

**Requirements:** RC-04–10, RC-12, RC-19. **Deliverables:** PhaseBalanced/v2 weighting, family-specific weighted population transforms, stable logistic loss and versioned candidates. Each training wave has mass one: half DC/half later when both exist, otherwise all to the available part; later divides mass equally over nonempty geometry cells and their rows. No future-class balancing. Document that completed-wave loss weights define a research population; require the 1/3 versus 1/2 counterexample and separate RealTick reliability rather than equating weighted calibration with real-market probability.

Retain L-direct/L-HMM comparisons under the revised clock and weights. Add GeometryLogRatio/v2: r=ln(dS)−ln(dT), nonnegative slope a (zero allowed), exact design v0..21, 1/23/25 non-intercept features for G-only/G-direct/G-HMM, 11 continuous transforms for augmented geometry heads. No raw-distance interactions or automatic distance-share fallback. Full bank: Rate, L-direct, L-HMM, G-only, G-direct, G-HMM, G-no-memory. The latter resets event prior to smoothed training occupancy and fits its own head; all candidates use matched rows.

Use fixed lambda grid [0.000001,0.00001,0.0001,0.001,0.01,0.1,1,10], intercept unpenalized. Implement design's deterministic projected Armijo/KKT optimizer for G families, L-BFGS for legacy linear, with explicit convergence failures. Do not modify the proven HMM trainer for attractive outcome labels.

Select on equal-fold mean joint Brier (half DC/half phase-later), then joint log loss within 1e−10; missing primary panel is InsufficientValidation. Family ties prefer Rate, G-only, L-direct, G-direct, L-HMM, G-no-memory, G-HMM; within family prefer larger lambda. Publish all candidate diagnostics and secondary conventional/native-event panels. Exclude a candidate from all-fold selection if any required fold fails; never average successful folds alone. Empty structural primary panels give InsufficientValidation; no eligible candidate on otherwise valid panels gives NoEligibleCandidate. Independently select each eligible family champion’s lambda, then the overall winner; freeze all champion/refit/control recipes. No test-based lambda selection or added calibrator.

**Tests/validation:** R-T03/04: independent gradient/convex optimum and KKT boundary tests, a=0, weighted transforms, feature dimensions, failure paths, save/load and independent metric fixtures. Revised phase fixture must yield Brier 0.58, log loss ln(5), ECE 0.725; joint Brier 0.335/log loss 0.9830564281864164. Check duplicate split-weight invariance, cell boundaries, identical cohorts and deterministic tie rules. Retain engine and legacy arithmetic regressions.

**Gate:** converged valid candidates or explicit failed-fit records, independently correct selection and complete artifacts. A flat rate/strong-shrinkage winner is valid; dynamic usefulness remains unproven. No fit may delete hard rows to appear successful.

## 6. R3 — prove probability arithmetic and identify model contribution

**Requirements:** RC-14, RC-22–23. **Deliverables:** independent static fair-walk oracle p(i)=i/8 and 12-step quarter-point moving-stop/native-extension enumeration versus backward DP, pinned exactly by design section 10. Independently transcribe/review native transition semantics, not just call the same helper twice. Verify initial (down trigger,up trigger)=(98,100) for up and (100,102) for down against native Enrich, not symmetric 98/102. Report candidate approximation error separately from oracle correctness.

Run fixed-context geometry sensitivity, alpha swaps, current EMA/ADX/DI/context perturbations and distinct physically consistent paths. Conditional geometry monotonicity is required; monotonic probability throughout a real wave is not. A one-tick gap does not guarantee near-certain success. Check state-permutation parity and zero alpha influence in direct models. Compare G-HMM with matched G-direct and G-no-memory; geometry improvements alone do not demonstrate sequence memory.

Audit first chronological ready up/down success/failure development cases at every real preterminal tick, plus previously examined November-24 regressions. Show indicators/availability, alpha held/advanced, native target, stop/latch, logits/contributions/p, all sample flags and actual resolution. No-event stops must be visible. Report coefficient norms/slope/KKT, intercept-only probability, quantiles, within-wave variation and calibration support.

**Tests/validation:** R-T05/06, independently computed oracle values, synthetic edge cases and indicator/context influence parity. Check the static oracle's reduced identity-transform head exactly, without treating it as a market prior. Test physical paths where context changes can reverse probability direction. Preserve failed/unsupported and uninteresting examples.

**Gate:** arithmetic/target behavior and influence explained; development results honest. No minimum probability range, 0.70 score or positive market advantage is required to pass correctness. Unsupported HMM usefulness must remain unclaimed.

## 7. R4 — freeze and evaluate fresh evidence once

**Requirements:** RC-11, RC-13, RC-15–16, RC-20–24. **Deliverables:** frozen final model/refit, hashes and fresh-test manifest; paired DC/phase-later primary metrics, conventional/native-event secondary panels, all-candidate development results and one fresh evaluation of every eligible frozen family champion, including Rate, G-direct and G-no-memory controls as well as G-HMM and the overall winner. No post-test family/grid/sampler/cohort changes. Refit HMM only on the declared earlier prefix before fitting all final champion heads; never reorder it afterward. A failed winner refit gives FinalRefitFailed without fallback/reselection; a failed control gives ComparisonUnavailable and blocks its dependent claim. Freeze each control’s own development-selected lambda, not the HMM head’s lambda.

Report weighted Brier, stable unclipped-logit log loss, fixed ten-bin reliability/ECE, counts/coverage, mandatory RealTick/v1 Brier/log-loss/reliability on all actual ready ticks, and first-qualifying-per-wave band outcomes. Report research-weighted and real-tick estimands separately; no test-fitted calibration. Paired whole-session descriptive bootstrap: 2,000 resamples, seed 20261129, repeated occurrences distinct, original within-wave weights preserved. Missing/empty/insufficient uncertainty or support remains explicit. Full-tick fresh wave examples use the chronological selection rule, not attractive curves.

Separate technical correctness, support, dynamic usefulness and HMM incremental value. Apply design 9.4/specification 5.1 verbatim: RepeatableGain requires joint-Brier gains >1e−10 in >=ceil(2F/3) folds and their mean, fresh joint and RealTick Brier gains >1e−10, and fresh joint/RealTick log loss no worse within 1e−10. Nonflat overall winner versus Rate plus global training targets and >=20 fresh sessions is required for Favorable exploratory signal. Separately assess frozen G-HMM versus independently tuned G-direct and G-no-memory with the same support and repeatability rules, regardless of overall winner. Report Favorable exploratory signal, No demonstrated advantage or Insufficient evidence, plus NoDynamicUsefulness for an exactly constant model or median within-wave RealTick range <=0.01 over common resolved waves with >=2 ready ticks. With no eligible ranges report InsufficientDynamicEvidence instead. Missing support/controls gives Insufficient evidence; valid supported failed comparisons give No demonstrated advantage. These fixed exploratory rules are not significance or calibration certification. Entry research may report timing/no-entry versus strict >0.25×δ with frozen probability thresholds; no execution, P&L or trading integration.

**Tests/validation:** R-T02/04/06/07, manifest lock/inspection checks, frozen per-family controls, any-fold failure exclusion, decision/equality/empty/support cases, old-terminal/new-DC roles, streamed-versus-explicit RealTick parity, paired cohorts, independent metrics/bootstrap occurrence handling, source trace to report audit and version-2 reload parity. No numeric forecast at terminal is fabricated from its observed label.

**Gate:** honest fresh report or a concrete UnseenDataUnavailable blocker. Smaller pre-frozen test samples can be reported as exploratory with support limitations; never relabel development data or extend the period until it passes.

## 8. R5 — reproduce, independently audit and close

**Requirements:** RC-01, RC-12–16 and all revised requirements. **Deliverables:** verification report mapping every RC and R-T to evidence, source/calculation/model/data hashes, test commands/results and exclusions. Perform two isolated deterministic complete revised runs on pinned qualified inputs; compare every semantic output, declare any nondeterministic metadata and verify original/reloaded model parity. Preserve historical baseline and reports.

**Tests/validation:** all R-T01–07 and retained applicable HMM-T01–08, including frozen SyntheticLearning/v1 without altered seeds or acceptance. Independently recalculate selected wave features, HMM emissions/forward updates, weighted transforms, head contributions and final metrics. Confirm no production/development trading writes. Document exact reproducibility tolerances and any environment limitation.

**Gate:** no unresolved correctness failure, complete provenance and reproducible revised outputs, with separate explicit support/usefulness/HMM conclusions. Lack of market edge is a completed negative research result; missing required unseen evidence is not a completed positive evaluation. List concrete blockers and work still possible. Do not stop simply because a phase completed, and do not activate deferred operational work.

## 9. Current authorization and status

This revision defines the next experiment; R0–R5 remain Not started. Only documentation and document-level arithmetic/consistency checks are authorized now. Existing code, tests, fitted models, original reports and trading data are unchanged. New implementation and test execution require a subsequent user request.
