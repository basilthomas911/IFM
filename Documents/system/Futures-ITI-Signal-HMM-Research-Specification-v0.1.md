# Futures ITI Signal HMM — Dynamic Wave Probability Research Specification

Version 0.7 · 2026-11-29 · Documentation only; revised implementation not started

## 1. Governing scope and historical boundary

Implement [design v0.14](Futures-ITI-Signal-HMM-Design-v0.1.md), SHA-256 `ccff764dd748a4f7ee3efe22cc0cc1971c4bab739a6eb089d6a69e7d263b829d`. Its sections 2–6 and 9–11 are normative; this specification makes their implementation and acceptance obligations explicit. The [current plan](Futures-ITI-Signal-HMM-Research-Implementation-Plan-v0.1.md) stages the work. Any conflict is a documentation defect to resolve before implementation, not permission to choose the easier rule.

C0–C4 are historical completed work: 92 tests passed and two runs reproduced 27 JSON files. Their weak, narrow probabilities did not demonstrate market advantage. Preserve [baseline design v0.12](Futures-ITI-Signal-HMM-Research-Baseline-C0-C4/Design-v0.12.md), [specification v0.5](Futures-ITI-Signal-HMM-Research-Baseline-C0-C4/Specification-v0.5.md), [plan v0.7](Futures-ITI-Signal-HMM-Research-Baseline-C0-C4/Plan-v0.7.md), verification reports and artifacts unchanged. Historical tests do not certify revised requirements. All R0–R5 stages are Not started.

Research remains local pure calculations, source files and isolated output files. No production actors, transport, database writes, UI, CI, orders, fills, financial reconciliation or deployment. The extended P0–P10 documents remain deferred. This is an HMM plus supervised outcome head, not an HMM-only generative first-passage model. The HMM learns event dynamics without outcome labels; supervised labels train the outcome head. Training the numerical engine correctly and demonstrating useful market probabilities are separate obligations.

## 2. Retained core and revised requirements

| ID | Required behavior | Normative design source |
|---|---|---|
| RC-01 | Local deterministic research runner/library and isolated files; no trading integration. | 1,11 |
| RC-02 | Qualified actual ES ticks, source ordering/identity, session/contract/roll and indicator availability. | 2 |
| RC-03 | Exact six native events, initialization exclusion, genuine DC waves, asymmetric first extension, carried per-tick stop/latch, resolution/censoring reasons. | 2,8 |
| RC-04 | K=3, six event categories, five contexts, seven continuous dimensions, fixed state identity and training transforms. | 3 |
| RC-05 | Exact mixed categorical/Gaussian emission, missing masks, Unknown context, variance floors and invalid-input rejection. | 4 |
| RC-06 | Stable forward filtering, normalized alpha, first-event pi then alpha×A; separate auxiliary next-event forecast. | 4 |
| RC-07 | Backward/gamma/xi for training only, segment boundaries respected; no smoothed state in forecasts. | 5 |
| RC-08 | Explicit EM priors/updates/convergence and unchanged SyntheticLearning/v1; seed selection uses training J only. | 5–5.1 |
| RC-09 | Versioned Linear22/v1 comparisons and new GeometryLogRatio/v2 heads, stable weighted logistic arithmetic and exact constraints/optimizers. Old DC-only selection is historical only. | 6 |
| RC-10 | Frozen seven-family bank with matched direct and no-memory controls; common structurally ready cohorts. | 6.3 |
| RC-11 | At least three predeclared forward development folds, matching HMM/head fits, available labels and frozen final refit/test chronology. | 9 |
| RC-12 | Version-2 portable local artifact, all transforms/schema/constraints/provenance and loaded inference parity; old bundles unchanged. | 9.1 |
| RC-13 | Separate event/snapshot traces, raw indicators, state updates/holds, contributions, probabilities and separately joined labels. | 2.1,9.1 |
| RC-14 | Retained numerical engine suite plus independent revised R-T01–07. No self-referential oracle. | 10 |
| RC-15 | DC and phase-later primary metrics, secondary panels, fixed bins, paired descriptive session bootstrap and full coverage/support reporting. | 9.1–9.3 |
| RC-16 | Separate technical completion, data support, dynamic usefulness and HMM contribution; negative results are valid. | 11 |
| RC-17 | SnapshotClock/v2: genuine events advance HMM once; causal price-only ticks hold alpha and refresh head inputs; terminal resolved before scoring. | 2.1 |
| RC-18 | Tick-union sampling and label-independent boundary entries, no fabricated ticks or last-before-exit hindsight. | 2.1 |
| RC-19 | PhaseBalanced/v2 training/transforms and joint DC/later selection; fixed grid/ties/missing-panel behavior. | 6.3,9.1 |
| RC-20 | Training inventory, directional boundary support and explicit ExploratoryOnly/InsufficientSupport; no outcome-based inclusion. | 9.2 |
| RC-21 | Inspection registry; all inspected November 3–25, 2025 sessions are development; fresh final test selected by availability before inspection. | 9 |
| RC-22 | Conditional geometry tests, independent hitting-probability oracles and full physical-path audits; no global monotonicity assertion. | 9.3,10 |
| RC-23 | Current 5-minute EMA/ATR and 1-minute OHLC ADX/DI influence audits, distinguished from last-event HMM emissions; no added EMA slope search. | 3,9.3 |
| RC-24 | Probability-led entry timing versus strict >0.25×locked threshold only; no fabricated executable fills, P&L or trading trigger. | 9.3 |

## 3. Data and forecast contract

Keep the native stop, first-extension and initialization contracts unchanged. EMA periods 20/50/200 and ATR period 14 use completed 5-minute bars; ADX period 14 uses completed 1-minute OHLC bars, with readiness/change readiness as design section 2. Use only causally available completed bars. Wave threshold/stop ATR is locked according to the design; EMA-gap normalization uses the latest available 5-minute ATR. Record both values and availability, rather than conflating them.

The seven HMM dimensions remain wave direction, ADX/100, adjacent ADX change/100, raw DI balance, two ATR-normalized EMA gaps and ln(1+event interarrival seconds), with categorical EMA/trend context. Event-only HMM emissions do not silently update between events. Current head EMA/ADX/DI/context can update between events. No EMA-slope feature is introduced.

Fit/evaluate the causal union of initial DC and genuine preterminal ITI events, first real tick in each UTC one-second active bucket, and first qualifying real tick per wave for each target/stop predicate: <=one tick, <=two ticks, <=0.10δ, <=0.25δ. Deduplicate by source row and retain all reason flags. Equal-price distinct source rows remain distinct. No real tick means no bucket sample; a jump to resolution creates no imaginary band sample. Produce full-real-tick traces for selected audit waves. Include post-resolution genuine events in HMM continuity without forecasts for the resolved wave. Terminal exclusion is per wave: one source tick may close the old wave, start a genuine new DC wave, advance HMM memory once and produce the new wave’s input-ready initial score. Preserve distinct wave/record-role identities; deduplicate within a wave, never suppress the new DC because an old terminal shares its source row. No new wave starts outside [open,cutoff).

Every snapshot records wave/source identity, source ordering, time/availability, current price and completed indicators, last native event identity/mode/time/count, event age, interarrival, held/advanced alpha, last-emission versus current-context provenance, locked δ/ATR, latest ATR, stop/latch/projected native extension, distances, sample reasons, features/transforms, z/p or unavailable reason. Terminal/outcome records are separate. Censoring discovered later must not remove an earlier input-ready forecast. A later source row at the same timestamp is later; never substitute a later forecast for a missing DC anchor.

## 4. Models, fitting and selection

Retain Linear22/v1 ordering from design 6.1 for L-direct/L-HMM comparisons, but apply revised weights/grid/selection. On price-only ticks event dummies and its elapsed feature describe the last genuine event and its interarrival; current indicator/geometry features refresh and alpha holds. Pin this adaptation with parity tests.

GeometryLogRatio/v2 uses positive unresolved normalized distances dS=s(price−stop)/δ and dT=s(native projected extension−price)/δ, r=ln(dS)−ln(dT). No arbitrary epsilon, quotient-log overflow, symmetric target substitution or raw distance interactions. Its nonnegative standardized-r coefficient a is allowed to be zero. G-only has 1 feature; G-direct 23; G-HMM/G-no-memory 25, excluding intercept. Exact shared v0..21 and 11 continuous transforms follow design 6.2. The full head is b+a*r_std+β·v+c0*alpha0+c1*alpha1. Static distance-share is an optional labelled reference, never an automatic real-market probability.

Conditional on other features fixed, a>=0 gives nondecreasing p with stop clearance and nonincreasing p with target gap. With a>0 and bounded other terms, continuous limits approach 1/0. Discrete tick gaps, native moving targets, latch/context changes and finite time preclude an unconditional market guarantee. No forecasts for a resolved wave at its terminal boundary; a new wave on that same source tick remains eligible as specified in section 3; observed outcomes are not artificial 0%/100% forecasts. Do not force an attractive range, positive minimum slope or rising probability at every favorable tick.

Fit weighted population training means/SDs using PhaseBalanced/v2, floor SD at 1e−6. Use stable label-conditional softplus/residual, both outcome classes, unpenalized intercept and L2 lambda/2 on every other coefficient. Freeze lambda grid [0.000001,0.00001,0.0001,0.001,0.01,0.1,1,10]. G fitting uses zero initialization, projected gradient (only a>=0), step 1 reset each iteration, up to 60 halvings, Armijo constant 1e−4, projected-gradient infinity tolerance 1e−6 and cap 10,000 iterations. The precise acceptance inequality and KKT rule are design 6.3. Nonfinite, search failure or nonconvergence invalidates the fit. Legacy linear uses L-BFGS, tolerance 1e−6, cap 1,000. Verify optimizers against independent small optima and finite differences.

Bank: Rate, L-direct, L-HMM, G-only, G-direct, G-HMM, G-no-memory. Rate is the Laplace-smoothed training-weighted frequency (sum(w*y)+1)/(sum(w)+2), with a finite constant logit and no lambda. No-memory shares fitted emissions but resets prior to smoothed training occupancy at each genuine event, holds its posterior between events and fits its own matching head. Seed selection uses earlier HMM training J only. Same paired cohorts/weights apply to candidates; any numerical/convergence failure in a required fold excludes that candidate from all-fold selection instead of dropping rows or averaging only successful folds.

Later geometry cells are BothNear, TargetNear, StopNear, Interior using normalized <=0.10 boundaries exactly as design 9.1. Per wave, divide later mass one equally among nonempty cells then equally among their rows. Training assigns DC mass 0.5 and later mass 0.5 when both exist; if only one exists it receives mass one, with missingness recorded. Never balance by future success. Common candidate rows and transforms use these exact weights.

Validation primary panels are DC (one initial anchor, weight one) and phase-balanced later. Secondary panels are conventional later 1/N and genuine-ITI later 1/N. Select family/lambda on equal-fold mean of 0.5*DC Brier+0.5*phase-later Brier, then equivalent joint log loss, metric ties within 1e−10. Missing either primary panel in a fold is InsufficientValidation. Across-family ties prefer Rate, G-only, L-direct, G-direct, L-HMM, G-no-memory, G-HMM; within-family ties prefer larger lambda. Report every candidate/fold, not only the winner. No post-test reselection, extra calibrator or grid search beyond this bank. Select an independently tuned champion within every eligible family before the overall winner; freeze/refit/evaluate all eligible family champions, including direct, no-memory and Rate controls, once on fresh paired records. A missing structural primary panel gives InsufficientValidation; valid panels but no all-fold eligible candidate gives NoEligibleCandidate. A failed final winner refit is FinalRefitFailed without fallback; a failed control refit is ComparisonUnavailable and prevents its dependent contribution claim.

## 5. Evidence and evaluation

Use at least three forward development folds: earlier HMM prefix, later head train, later disjoint validation blocks. Later folds may use previous validation only once labels are available. Purge whole waves/unavailable labels and fit transforms on training only. Each fold's head uses its own matching fixed HMM state identity. Final refit fixes an earlier HMM prefix and a later development head pool, including past development validation only if predeclared; never refit/reorder HMM after fitting its head.

Before fresh-test access freeze manifests, inspection registry, final refit recipe, hashes, family/lambda, cohorts/sampling/weights, transforms and seeds. Planning targets: >=1,000 resolved head-fitting waves across >=20 sessions, >=100 successes and >=100 failures overall; for each directional near-target/near-stop <=0.10δ support claim, >=50 distinct waves across >=10 sessions. Count <=one/two-tick bands separately. These are evidence targets, not mathematical implementation gates or precision guarantees; no minimum class count within each rare band. Below-target fit is ExploratoryOnly; affected band claims InsufficientSupport.

Choose a new test calendar by availability before inspecting outcomes/support; target 20 complete sessions. No extend-until-positive or extend-until-counts rule. No qualifying unseen block gives UnseenDataUnavailable, while independent numerical/development work can continue. Previously inspected November data is not a fresh test.

Report counts, missingness and loss mass by phase/distance/direction, EMA alignment, ADX <20/20–25/>=25 and strengthening/weakening, latch, time remaining and terminal reason. Assess band calibration using first qualifying snapshot per wave as well as phase-weighted panels. Repeated visits are correlated observations. Empty bins/panels and unsupported regions remain explicit.

Metric formulas, unclipped finite-logit log loss, fixed ten-bin reliability/ECE and 2,000 paired whole-session bootstrap resamples (seed 20261129) follow design 9.1. Repeated blocks are distinct occurrences; preserve original within-wave weights. Fewer than two sessions gives InsufficientUncertainty. Intervals are descriptive. Independently reproduce legacy fixture W=2/Brier=0.175/log loss=0.5108256237659907/ECE=0.30 and revised fixture W=2/Brier=0.58/log loss=1.6094379124341003/ECE=0.725, with joint Brier=0.335 and joint log loss=0.9830564281864164. These are fixtures, not market results.

Choose first chronological input-ready up/down success/failure waves for full-tick audit; retain inspected November-24 examples as development regressions. Show every real preterminal forecast, current indicators, alpha, geometry, sample/event markers and actual terminal including stops with no ITI event. Fixed-input perturbations and physical replay paths are separate tests; higher ADX need not favor a countertrend wave. Report coefficient/KKT diagnostics, quantiles, within-wave variation and conditional alpha/EMA/ADX influence. Claim HMM contribution only from repeatable fresh gains over matched direct and no-memory controls, not from geometry improvements alone.

### 5.1 Probability interpretation, actual clock and frozen conclusions

PhaseBalanced/v2 optimizes a research-weighted population. Its completed-wave cell/row counts can change relative loss weights of identical causal features; no future inputs are leaked, but calibration under those weights is not calibration under real-tick sampling. Preserve the training/selection objective and label p as an unverified real-market probability until its separate clock-based reliability is examined. The independent 1/3 versus 1/2 counterexample in design 9.1 is required evidence, not a correction formula.

Require RealTick/v1 metrics and fixed-bin calibration on every structurally ready real preterminal tick in every admitted validation/test wave/session, w=1 per source-row/wave forecast, including initial DC and ticks outside the union. No cell/wave renormalization; longer/higher-rate waves contribute more observations. Trace censored-label forecasts for coverage but exclude unknown labels from binary metrics. Current tick policy and causal feature representation define the conditional outcome target. This mandatory audit does not select lambda or imply independent ticks. Use paired whole-session bootstrap and exact streaming per-session sums/bin counts plus per-wave ranges if full storage is impractical; verify streaming against explicit records. Boundary first-visit cohorts use actual ready ticks. Report both research-weighted and real-tick reliability, empty regions and support; no test-fitted calibrator.

Adopt design 9.4 exactly. RepeatableGain(M,C): joint-Brier improvement >1e−10 in at least ceil(2F/3) required development folds and in the equal-fold mean; fresh joint and RealTick Brier improvements >1e−10; fresh joint and RealTick log loss no worse within 1e−10. Independently tuned frozen family champions are compared on all required folds/common records. Missing/failed controls cannot be replaced after test inspection.

NoDynamicUsefulness means an exactly constant model or median per-wave RealTick probability range <=0.01 (one percentage point), over common resolved-label waves with >=2 ready ticks, each wave weighted once. No eligible ranges takes precedence and gives InsufficientDynamicEvidence. Report range quantiles/counts and censored-wave diagnostics; this is an exploratory classification, never a coefficient constraint or selection criterion.

Favorable exploratory signal for the overall winner requires nonflat behavior, RepeatableGain(winner,Rate), the final global head-fitting targets and >=20 fresh complete sessions. Valid supported comparisons that fail give No demonstrated advantage; missing support/comparisons/required evidence gives Insufficient evidence. A directional boundary claim also requires its own support target. HMM contribution is a separate result for frozen G-HMM, even if another family wins: same global training/fresh-session support, nonflat behavior and RepeatableGain against both G-direct and G-no-memory. Report descriptive uncertainty and observed RealTick/boundary calibration independently; these Boolean rules certify neither economic value nor reliable calibration. Freeze all rules before fresh access.

The moving-stop oracle starts with (down trigger,up trigger)=(98,100) for an up DC and (100,102) for a down DC at price 100/threshold 2. Check against native Enrich before path enumeration; a symmetric (98,102) initial state is invalid for this fixture.

## 6. Test and closure contract

| Tests | Acceptance |
|---|---|
| HMM-T01–05 | Preserve independent emission/forward/backward/EM and frozen SyntheticLearning/v1 acceptance unchanged. |
| HMM-T06–08 | Preserve historical head/replay/reproducibility fixtures; their DC-only selection does not substitute for revised tests. |
| R-T01 | Two-clock/snapshot-union causality, once-only event updates, old-terminal/new-DC same-tick forecast eligibility and no-event stop handling and future-mutation tests. |
| R-T02 | Data inspection/support/fold/refit leakage and readiness tests. |
| R-T03 | Geometry dimensions/transforms, independent gradients/optima, projected Armijo/KKT/failure handling and conditional monotonicity. |
| R-T04 | Independent phase-weight/metric fixtures, selection/ties/common cohorts, any-fold failure exclusion, independently tuned family champions, missing-panel and duplicate-weight invariance; weighted-versus-real-tick counterexample and streamed all-tick parity. |
| R-T05 | Static fair-walk p(i)=i/8 and independent enumeration versus backward DP for pinned 12-step moving-stop/native-target paths, with native direction-specific trigger parity, as design section 10. |
| R-T06 | Full-tick wave reports, indicator/alpha influence, direct/no-memory controls, state permutations and calibration coverage. |
| R-T07 | Version-2 artifact/load parity, isolated reruns/provenance, section 9.4 decision boundaries, no-range/flat/missing-control cases, final-refit failure without reselection, honest support/fresh-test/claim status and unchanged baseline. |

Tolerances: row/alpha sums 1e−12; deterministic posterior/score agreement absolute 1e−10; tiny likelihood comparisons in log space where appropriate. Gradient finite differences step 1e−6/tolerance 1e−5 on nonsaturated fixtures. Retain frozen synthetic generator/seeds and acceptance >1e−6 nats/event versus both comparators exactly as design 5.1. New tests are specified, not implemented or run in this revision.

Close technical completion only with independent evidence and reproducible revised reports. Publish data support, dynamic usefulness and incremental HMM result separately: Favorable exploratory signal, No demonstrated advantage or Insufficient evidence. A flat winner can be mathematically correct and still NoDynamicUsefulness. Signal timing research can compare first p>=tau with strict >0.25×threshold (25%, not 0.25%); thresholds freeze on development and no economic claims/fills follow. No code or new model training is authorized by this documentation update.
