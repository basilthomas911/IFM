# Futures ITI Signal HMM — First Research Implementation Plan

Version 0.7 · 2026-11-29 · C0–C4 implemented/verified; exploratory usefulness remains unproven

## 1. Model before infrastructure

Implement [design v0.12](Futures-ITI-Signal-HMM-Design-v0.1.md) and [research specification v0.5](Futures-ITI-Signal-HMM-Research-Specification-v0.1.md). Design SHA-256: `c068d0e6e91caff433118e75e8a9dc23e1cc3c142a08c4bb3241dc8c223919a9`. Specification SHA-256: `c47e18a40d8aa7ea896b48f89be77b5a4c4f24c89442c18119b81159d5548ebb`.

The work now centers on HMM likelihood/filtering/learning and the head that estimates first-extension-before-stop probability. Build a local deterministic C# research runner and inspect its mathematical and unseen-data outputs before any services/UI work. The [previous extended plan](Futures-ITI-Signal-HMM-Research-Implementation-Plan-v0.2-Extended-Scope.md) is deferred; its P0–P10 operational/economic gates do not block these core milestones.

C0–C4 are implemented as an isolated numerical library, local replay/pilot runners and independent tests; see the [C0 verification report](Futures-ITI-Signal-HMM-C0-Verification-v0.1.md), [C1 verification report](Futures-ITI-Signal-HMM-C1-Verification-v0.1.md) and [C2–C4 verification report](Futures-ITI-Signal-HMM-C2-C4-Verification-v0.1.md). Training has been verified on independent numerical fixtures, frozen held-out synthetic data and an ordinary-session actual ES exploratory pilot. All 92 tests pass; two complete runs reproduce 27 JSON files byte for byte. The pilot does not demonstrate a useful market advantage: no score reaches the locked 0.70 threshold, and the historical-rate baseline is better on both panels. Technical completion and predictive usefulness remain separate. Live broker/development-data writes are excluded. Outputs stay in a separate local research directory. No actors, NATS/database setup, Rust UI, distributed access-control service, live shadow, CI changes or trade triggers were implemented.

| Milestone | Depends on | Main result | Status |
|---|---|---|---|
| C0 | None | Parameter/emission/forward engine verified by exact fixtures | Complete: 32 tests + 7 CLI checks passed |
| C1 | C0 | Backward/EM trainer verified on hand cases and synthetic data | Complete: combined 57 tests + 9 CLI checks passed |
| C2 | C0 | Minimal actual-market observation/episode replay and valid labels | Complete: 11,346,718 ticks; qualified ordinary-session pilot and regression/oracle checks |
| C3 | C1,C2 | Fitted head/baselines, complete local artifact and event trace | Complete: both heads fitted; common DC selection; zero reload score difference |
| C4 | C3 | Locked unseen pilot report and model-usefulness conclusion | Complete: 92 tests; independent source/math audit; 27 byte-identical rerun files; insufficient high-p evidence |

C1 and C2 do not depend on each other; neither can justify skipping the other's evidence. C3 needs both. Fixtures can use K=2 or reduced continuous dimension; the real initial research model remains K=3,D=7. Do not confuse a passing fixture with favorable market predictions.

## 2. C0 — implement the HMM likelihood and forward engine

**Requirements:** RC-01, RC-04–06, RC-14. **Tests:** HMM-T01–03.

**Deliverables:** pure parameter/observation structures; exact categorical/context/Gaussian likelihood with masks; log-sum-exp forward filter, sequence log likelihood and six-way next-event forecast. Expose prior, log emission and alpha for inspection rather than hiding all arithmetic behind one scalar.

**Validation**

- Hand-check dimensions/row sums, Gaussian densities including values above one, genuine zero versus missing mask and invalid/nonfinite failure behavior.
- Implement an independent tiny hidden-path enumeration oracle, not a wrapper around forward code. Use prefix paths for alpha and full paths for total likelihood.
- Reproduce the original two-state categorical fixture and the three-state mixed-emission example from the design. Verify alpha sums within 1e−12 and posterior/score fixture tolerance 1e−10.
- Compare reference scaled recursion and log implementation; long sequences retain finite log likelihood when raw products underflow.
- Verify state permutation invariance and pi initialization/segment resets. Do not use argmax hidden state as the success probability.

**Gate:** HMM likelihood/filtering demonstrably works on independent known calculations. No market pipeline or production integration is required to close C0. **Passed:** 32/32 numerical tests, 7/7 CLI checks and zero-warning Release build; see the verification report. Only C0 forward/prefix portions of the shared test groups are closed; gamma/xi and outcome-head checks remain later milestones.

## 3. C1 — implement backward recursion and model training

**Requirements:** RC-07–08, RC-14. **Tests:** HMM-T02, HMM-T04–05.

**Deliverables:** training-only beta/gamma/xi; explicit pi/A/E/Q/mu/variance updates; multiseed initialization/convergence and per-iteration diagnostics. Follow design section 5, including priors/floors/masks and no cross-segment transitions.

**Validation**

- Independent full-path oracle matches gamma/xi on tiny sequences; future events can affect gamma but must never change an already computed alpha prefix.
- Manual expected-count fixtures verify every update, updated-mean variance, categorical pseudocounts, zero observed-weight handling and variance floor.
- Generate the frozen SyntheticLearning/v1 fixture from design 5.1: K=3,D=1 and its declared pi/A/E/Q/Gaussians, xorshift64*/Box–Muller draw order, training 40×100 events with seed 73013 and held-out 20×100 with seed 91009. Reset each segment; pin generated hashes before debugging. Trainer seeds remain [11,29,47]. Hidden truth is diagnostic only.
- Fit transforms/model and select seed only on training J. Score untouched synthetic segments with unpenalized forward log likelihood. Require >1e−6 nats/event mean improvement against both the fixed uniform untrained comparator and the fitted-emission/no-memory comparator using training posterior occupancy. This is the held-out learning gate, not merely an increasing training objective. Inspect permutation-aware parameter/occupancy recovery separately; mathematical bug fixes may not change the frozen data/settings.
- Repeated runs reproduce seeded results; deliberate nonconvergence/numeric failure is reported. Enforce maximum iterations and distinguish raw likelihood from the penalized objective.
- Review transition matrices, occupancy, emission means, floor hits and near-unused states; pathological outputs are diagnostics, not reasons to manually assign profitable state labels.

**Gate:** mathematical training tests pass, a synthetic model is fitted reproducibly and both frozen held-out likelihood comparisons pass. A training objective increase is not market performance evidence. **Passed:** combined C0/C1 suite 57/57, 9/9 CLI checks and zero-warning Release build. All three default seeds converged; selected seed 11 improved held-out mean log likelihood by 2.051876172 nats/event over uniform untrained and 0.696212847 over fitted-emission/no-memory. HMM-T02 posterior portions and HMM-T04–05 are closed for C1; see the [C1 verification report](Futures-ITI-Signal-HMM-C1-Verification-v0.1.md).

## 4. C2 — prepare minimal causal market replay

**Requirements:** RC-02–03, RC-11, RC-14. **Tests:** HMM-T07.

**Deliverables:** file-based actual-contract tick reader or adapter to the existing replay entry point; qualified five-minute ATR/EMAs and one-minute OHLC ADX; ordered observation vectors, episode states and binary/censored label files. Reuse pinned detector/stop/EMA/ATR calculations without starting production actors/services.

**Validation**

- Indicator hand fixtures confirm EMA/ATR seeding and smoothing, 200/14/29 readiness, DM ties, zero denominators, bar close/availability and missing versus empty intervals. Reject legacy close-price/DX under the OHLC ADX identity.
- Reproduce exact upward/downward success and failure paths, inclusive stop hit, half-δ latch/no loosening, no-event stop, strict >1δ extension and directional band differences.
- Test seed exclusion, identity deduplication, terminal order, per-event history continuity and nearest cloned-state projection. Keep source conversion semantics and off-grid stop audit levels.
- Calendar/cutoff/roll/gap cases censor honestly. Future indicator changes cannot alter prior observations; no episode spans partitions.
- Select a bounded complete-data pilot by availability, record data/split hashes before test outcome inspection, and preserve sufficient earlier warmup. No full-year dataset is required merely to debug the engine. Missing calendar/data evidence blocks affected real-data claims; synthetic fixtures remain clearly separate.

**Gate:** actual replay produces trustworthy observable/label files, with exclusions and unavailable reasons. No head fitting or cash P&L is claimed by this gate. **Passed:** the pinned seventeen-session ordinary November-2025 pilot processes 11,346,718 ticks into 47,822 accepted non-bootstrap events and 482 waves. Native detector/stop/EMA/ATR reuse, separate OHLC ADX, documented path fixtures and independent actual-source indicator/stop/terminal checks pass. Other holiday/roll/gap profiles require corresponding qualification; unsupported input files block rather than fabricate labels. See the C2–C4 report for exact scope and provenance.

## 5. C3 — fit the probability head and strong baselines

**Requirements:** RC-09–13, RC-14. **Tests:** HMM-T06–07; artifact component of HMM-T08.

**Deliverables:** exact 22-column outcome head, nine continuous head transforms, weighted loss/gradient and validation regularization; historical-rate/direct logistic baselines; one complete local model file and per-event numeric trace.

**Validation**

- Verify stable sigmoid/softplus at extremes, wave weights=1/N, intercept unpenalized, both training classes required and gradient against independent finite differences (step 1e−6,tolerance 1e−5 on small nonsaturated fixtures).
- Use chronologically earlier HMM fit, subsequent head-training/validation sessions and later untouched test. Fit both transform sets only on their proper training data; score with forward alpha, never gamma or future labels.
- Direct comparator omits alpha, retains other direct head columns and adds raw DI/elapsed. Training remains 1/N per-wave weighted. Choose lambda separately per model on the same input-ready/resolved validation DC-anchor cohort, w=1 each, by Brier then log loss then larger lambda on ties within 1e−10. Never replace a missing DC score with a later score; no usable anchors yields InsufficientValidation. Test that later-snapshot metrics cannot silently determine lambda.
- Verify label-conditional stable logit loss at ±1000, with no probability clipping; training gradients retain the equivalent stable residual. Reproduce the later-panel metric fixture: Brier=0.175, LogLoss=0.5108256237659907, ECE=0.30; verify equal-weight DC versus 1/N later-only weights. This tests the report/selection mathematics as well as the optimizer.
- Reproduce supplied three-state alpha→head example with identity toy head transforms: p=0.6753125998264115 then 0.7280283308904112, falling to 0.6802933103026851 on the pullback. These are chosen fixture outputs, not trained forecasts.
- Save/reload all HMM/head/schema/transforms/provenance and compare original/loaded inference within 1e−10. Output contributions/z/p or an unavailable reason; eventual outcomes remain separate from inputs.

**Gate:** probability calculation is completely traceable and numerically verified, with reproducible fitted research artifacts. Do not require production serializers/persistence or attractive p values. **Passed:** HMM seed 47 selected on earlier training only; both heads fit 2,116 snapshots/146 waves and select lambda 10 using 180 identical validation DC anchors. Full local artifact and raw-to-score traces are retained; original/reloaded logit difference is zero. Independent gradient, feature/weight, transform, selection, metric and artifact tests pass.

## 6. C4 — inspect a locked unseen research pilot

**Requirements:** RC-11–16. **Tests:** HMM-T08 plus complete C0–C3 evidence.

**Deliverables:** deterministic fresh local rerun; DC/later-snapshot forecast files; calibration, coverage and baseline comparison report; inspectable high-probability cohorts and explicit conclusion.

**Validation**

- Freeze dataset, split, feature schema, seeds, regularization rule and high-p bins/thresholds before test inspection. Keep whole waves/sessions together and purge unavailable labels at fitting cutoffs. If test results guide a revision, use new unseen data for the next evaluation.
- Independently check the exact design 9.1 metrics: separate DC anchors (w=1) and strictly later nonterminal snapshots (w=1/N per wave), same paired cohorts, weighted Brier and original-logit stable log loss without clipping. Keep optional all-event panels distinct; empty denominators are InsufficientEvidence, not zero.
- Validate all ten half-open calibration bins, final p=1 inclusion, boundaries p=0/0.1/0.9/1, weighted reliability/ECE and the three-score fixture. Display forecast counts, distinct waves/sessions and weighted masses, including sparse/empty bins. Report all waves, not only favorable cohorts.
- Descriptive uncertainty: 2,000 paired whole-session bootstrap replicates, seed 20261129; preserve within-wave weights and treat repeated sampled blocks as distinct occurrences. Fewer than two sessions gives InsufficientUncertainty. Test that no ID deduplication or uneven wave weights alter the bootstrap. No new real-market performance gate is introduced.
- Compare high-p observed success with historical/direct baselines and lower-p cohorts, including direction/EMA/ADX breakdowns with clear insufficient-evidence labels. Confidence/uncertainty must reflect session/wave dependence; small pilot results do not become confirmatory significance claims.
- Reproduce training/artifact/event outputs from the pinned inputs/seeds, ignoring only run IDs/physical output timestamps. No services or financial restart infrastructure is necessary: rerun from input files in a fresh local output directory.
- Keep technical completion distinct from Favorable exploratory signal, No demonstrated advantage or Insufficient evidence. A failed fit or invalid dataset is a blocked/failed pilot, never a favorable score demonstration.

**Gate:** the HMM/head has passed core numerical tests and produced an honest reproducible unseen report. Positive performance is a research outcome to investigate, not a condition to manufacture or a production permission. **Passed:** November 24–25 test evaluation follows frozen fitting/selection and produces 40 DC anchors plus 488 later snapshots. Independent Python source/math checks pass; two complete local runs reproduce all 27 replay/model/trace/report JSON files byte for byte. The locked high-p cohort is empty; useful predictive advantage is not established. The report preserves the inspected-date correction and prior archive-use qualification, descriptive uncertainty, all coverage/cohorts and negative findings. This is an exploratory HMM holdout, not a pristine confirmatory market holdout.

## 7. Traceability and deferred work

| Requirements | Milestones | Core evidence |
|---|---|---|
| RC-01 | C0 | Local isolated runner boundary |
| RC-02–03 | C2 | HMM-T07 |
| RC-04–06 | C0 | HMM-T01–03 |
| RC-07–08 | C1 | HMM-T02, HMM-T04–05 |
| RC-09–10 | C3 | HMM-T06 |
| RC-11 | C2–C4 | HMM-T07–08 |
| RC-12–13 | C3–C4 | HMM-T06, HMM-T08 |
| RC-14 | C0–C4 | HMM-T01–08 |
| RC-15–16 | C4 | HMM-T08 and honest pilot conclusion |

Tests belong in the smallest appropriately owned existing C# suites or a research-focused test project if existing layering requires one; record actual commands when implemented. Numerical oracles must remain independent. No Rust UI or running-backend test suite is a prerequisite for this first model experiment. Run meaningful focused tests, not a blanket system rebuild/restart.

After reviewing model results, separately decide whether to run a larger confirmatory study, investigate probability-led versus strict >0.25δ signal timing, build an executable-quote economic backtest, or enable read-only shadow/UI. Their requirements remain in the archived extended documents for later revision/authorization. Do not silently apply those gates to C0–C4 or connect a promising research p to a live order.

C0–C4 first-round research code and technical verification are complete. HMM-T01–08 are covered for the declared bounded pilot, with 92 passing tests, an independent raw-source/numerical audit and a full deterministic rerun. No useful market edge is established. No executable-fill economic backtest, production integration, CI workflow or trading-data change has occurred. The design/specification hashes above remain the unchanged mathematical baseline; their drafting-time status text is historical, while this plan and the verification reports record implementation progress. See [research README](../../research/README.md) and [on-demand verification](../../research/Run-Pilot.ps1) to repeat the experiment. Larger/new unseen studies and the archived operational/economic scope remain separate later work.
