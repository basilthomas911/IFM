# Futures ITI Signal HMM — First Research Specification

Version 0.5 · 2026-11-29 · Model implementation requirements only; nothing implemented

## 1. Governing scope

This specification implements [design v0.12](Futures-ITI-Signal-HMM-Design-v0.1.md), SHA-256 `c068d0e6e91caff433118e75e8a9dc23e1cc3c142a08c4bb3241dc8c223919a9`. Its mathematical sections 3–7 and metric contract 9.1 are normative for this round. The aim is to prove the HMM works and investigate favorable unseen probability cohorts, not prepare a production service or force optimistic outputs.

The [extended specification v0.3](Futures-ITI-Signal-HMM-Research-Specification-v0.3-Extended-Scope.md) and [extended implementation plan](Futures-ITI-Signal-HMM-Research-Implementation-Plan-v0.2-Extended-Scope.md) are deferred historical references. Their actor, transport, UI, operational-release, full-year confirmatory and economic gates do not apply to first-round completion. Their historical links may point to newer current documents. This current specification and the [current plan](Futures-ITI-Signal-HMM-Research-Implementation-Plan-v0.1.md) take precedence for the first experiment.

The architecture remains HMM plus supervised logistic outcome head. HMM filtered state/next-event distributions are distinct from the head's first-extension-before-stop estimate. No pure HMM first-passage engine or live trade-trigger integration is claimed.

## 2. Required implementation behavior

| ID | Requirement | Design source |
|---|---|---|
| RC-01 | One deterministic local C# runner/library with file inputs/artifacts and isolated output directory; no service deployment, broker routes or development financial writes. | Sections 1,9,11 |
| RC-02 | Qualify actual ES ticks, order/identity, contract/calendar/roll, completed indicators and declared availability; bounded pilot data plus warmup is sufficient. No fabricated fills or daily-bar substitution. | Section 2 |
| RC-03 | Exact six-event mapping; exclude initialization seeds; reconstruct genuine episodes/first extension and per-tick carried stop with asymmetric detector behavior, terminal reasons and censoring. | Sections 2,8 |
| RC-04 | K=3, E=K×6, Q=K×5, pi/A and seven diagonal-Gaussian dimensions in the stated order; pin transforms and state index identity. | Section 3 |
| RC-05 | Exact mixed emission/log-density, missing masks, Unknown category, positive variance and strict invalid-input handling; density may exceed one. | Section 4 |
| RC-06 | Stable log-sum-exp forward filtering and normalized alpha; first-event pi, later alpha×A; auxiliary six-way next-event distribution separate from target score. | Section 4 |
| RC-07 | Scaled-reference/log-domain backward, gamma and xi with no segment-boundary transitions; never use smoothed gamma in scored features. | Section 5 |
| RC-08 | Explicit EM updates/priors/masks/floors/convergence plus frozen SyntheticLearning/v1 held-out acceptance against untrained and no-memory comparators; seed choice uses training J only. | Sections 5–5.1 |
| RC-09 | Twenty-two-column head, nine continuous transforms, stable sigmoid/label-conditional softplus, 1/N training weights and unpenalized intercept. Lambda selection uses equal-weight initial DC-anchor Brier, then DC log loss, then larger lambda on ties within 1e−10; no-anchor validation is InsufficientValidation. | Sections 6,9.1 |
| RC-10 | Historical-rate and strong direct-feature logistic baselines; direct comparator omits alpha, retains all direct head features and adds raw DI/elapsed. Identical cohorts/splits and training-only transforms. | Sections 6,9 |
| RC-11 | Chronological whole-session/wave HMM/head/validation/test partitions; exact window recorded before test inspection; only available prior labels, no future bars/smoothing/transforms or in-sample outcome evaluation. | Section 9 |
| RC-12 | One portable local file bundle containing all HMM/head/transforms/schema/provenance; loaded-model inference matches original within deterministic tolerance. No production serializer/database required. | Sections 9–10 |
| RC-13 | Per-seed training diagnostics and per-event numeric trace from raw inputs to emissions/prior/alpha/head contributions/z/p; separate eventual label and unavailable/censoring reasons. | Sections 7,9 |
| RC-14 | Independently verified tiny-case oracles, all HMM-T01–08 tests and computed fixtures; explicit test evidence rather than solely testing implementation against itself. | Section 10 |
| RC-15 | Untouched pilot report with separate equal-weight DC and 1/N later panels; weighted Brier, unclipped finite-logit log loss, ten-bin reliability/ECE, exact empty/boundary behavior and 2,000 session-block descriptive bootstrap replicates/seed 20261129; coverage and negative/insufficient results retained. | Sections 9–9.1,11 |
| RC-16 | First-round completion and predictive usefulness are separate. No coefficient/threshold/date tuning on test data to create favorable-looking probabilities; no economics or production decision from a label/probability alone. | Sections 1,9,11 |

## 3. Verification and acceptance

| Evidence | Passing technical result |
|---|---|
| HMM-T01 | Parameter dimensions/row sums, Gaussian values/masks and failure paths correct. |
| HMM-T02 | Independent prefix/full-path enumeration matches alpha/likelihood/gamma/xi for tiny K=2/3,T<=4 fixtures. |
| HMM-T03 | Original categorical and new three-state mixed fixtures match; log/scaled parity, long-sequence stability and event continuity hold. |
| HMM-T04 | Manual EM expected-count updates, masks, floors, objective/convergence and seeds are reproduced. |
| HMM-T05 | SyntheticLearning/v1 K=3,D=1; train 40×100 seed 73013, hold out 20×100 seed 91009. Require held-out mean forward log likelihood improvement>1e−6 nats/event against both uniform untrained and fitted-emission/no-memory comparators; fitted seed selected on training J only. |
| HMM-T06 | Head arithmetic/gradient/weighting/intercept/schema/save-load plus common DC-anchor lambda cohort and tie rules, stable unclipped-logit evaluation and the independent Brier/log-loss/ECE metric fixture. |
| HMM-T07 | Exact replay success/failure paths, no-event stops, ready/causal inputs, split purge and unavailable/censoring behavior pass. |
| HMM-T08 | Fresh local pilot/reload parity; exact DC/later weights, ten-bin boundaries/empty panels, paired descriptive session-block uncertainty and all counts/provenance with no test-based selection. |

Use design tolerances: row/alpha sums 1e−12, deterministic posterior/score comparisons absolute 1e−10; compare log likelihood for tiny raw products and document any relative likelihood comparison. Finite-difference head-gradient tolerance 1e−5 with step 1e−6 on nonsaturated fixtures. A failed fit/numerical check produces explicit failure, never a fabricated probability.

The three-state computed example yields p=0.6753125998264115 then 0.7280283308904112, followed by a pullback score of 0.6802933103026851, with the fixed supplied model/head values. These are mathematical fixture outputs, not calibrated real-market forecasts. Higher output alone is not an acceptance criterion.

Core completion requires technical checks and a reproducible pilot report. Report statistical conclusion separately as Favorable exploratory signal, No demonstrated advantage or Insufficient evidence. If data/model fitting cannot support a pilot, mark it blocked/failed rather than a successful prediction demonstration. No minimum 1,000-wave gate or production-support test is required merely to prove the first mathematical implementation; larger unseen evidence is necessary for stronger claims later.

### 3.1 Locked selection, metrics and synthetic acceptance

Training weights remain 1/N per wave across eligible fitted snapshots. Regularization selection is deliberately different: one initial numeric DC anchor per wave on a common resolved/input-ready validation cohort, same for every converged lambda and both models. Never substitute later scores or silently change selection weights. Lambda grid [0.001,0.01,0.1,1,10]; Brier then log loss, then larger lambda on ties within 1e−10.

Pilot DC weights are 1 per wave; later-only weights are 1/N within each wave, excluding DC and terminal/null/censored records. For W=sum w, Brier=sum w*(p−y)^2/W. LogLoss=sum w*softplus((1−2y)*z)/W using stable softplus=max(a,0)+log1p(exp(−abs(a))); preserve finite original z and do not clip p. Rate baseline supplies its finite logit. W=0 gives InsufficientEvidence. Nonfinite logits fail numerically.

Ten fixed calibration bins [0,0.1),...,[0.9,1] use those same panel weights: ECE=sum bin_weight/W*abs(weighted mean p−weighted mean y). Report forecast/wave/session counts and masses without deleting sparse/empty bins. The later-panel hand fixture in design 9.1 must give Brier=0.175, LogLoss=0.5108256237659907 and ECE=0.30. Bootstrap descriptive intervals use 2,000 whole-session resamples, seed 20261129, preserving paired records/within-wave weights and distinct repeated-block occurrences; fewer than two sessions gives InsufficientUncertainty. Additional high-p cohorts are locked before test access.

SyntheticLearning/v1 follows design 5.1 exactly, including its ground-truth matrices, fixed unsigned-64 xorshift64* uniform/Box–Muller draw order, seeds and segment resets. Fit all transforms and seed selection on training only. The untrained baseline is uniform pi/A/E/Q with standardized Gaussian mean 0/variance 1. The no-memory baseline shares fitted emissions but pi/every transition row use smoothed training posterior occupancy. Held-out comparison uses unpenalized forward log likelihood per 2,000 events; both improvements must exceed 1e−6 nats/event. Do not train on generated hidden truth or tune against held-out fixture data. Exact parameter recovery is diagnostic, permitting state permutation; mathematical bug fixes are permitted without changing this frozen fixture. These are engine tests, not market-performance gates.

## 4. Follow-on research boundary

Probability-led entry remains the follow-on objective: compare signal timing with the native strict >0.25×locked δ condition, including its non-distance checks and native audit distinctions. A normalized comparison must keep wave side and carried stop consistent. The first round may report signal/no-entry timing; it must not invent executable fills, ledger P&L or risk conclusions.

Executable-quote economic testing, the earlier separate economic holdout, planned-flat/latency/liquidity rules and operational integration belong to a separately requested later scope. Do not silently activate archived support plans. All implementation milestones are Not started; this document creation implements or runs no application code/tests/model fitting.
