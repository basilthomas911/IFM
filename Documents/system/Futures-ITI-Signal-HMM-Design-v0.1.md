# Futures ITI Signal HMM — First Research Implementation

Draft v0.14 · 2026-11-29 · Five-finding consistency revision; documentation only

## 1. Research question and scope precedence

Can a correctly implemented HMM extract useful information from ITI sequences, five-minute EMA state and one-minute ADX/DI, improving the probability estimate of **first OvershootExtended before the carried trailing stop and session expiry**?

The C0–C4 engine and first pilot are complete, but useful dynamic probability prediction was not established. This revision addresses the approximately 18% base-rate output, DC-only hyperparameter selection, sparse near-boundary training observations and the absence of a learned geometry response. Implement the next experiment locally, using files and pure calculations. Favorable means calibrated, discriminating forecasts at DC **and throughout unresolved waves**, with improvement over strong non-HMM comparators. Outputting larger numbers or a wider range is not a success criterion.

Architecture remains **HMM plus supervised outcome model**. The original 22-column linear head is a comparison model. Section 6 adds a constrained nonlinear geometry candidate and explicit tests of whether HMM state information adds value. Neither head is a pure HMM first-passage calculation; a separate generative price/stop model remains outside this revision. The auxiliary six-event distribution still comes directly from the HMM.

The exact completed baseline is preserved as [design v0.12](Futures-ITI-Signal-HMM-Research-Baseline-C0-C4/Design-v0.12.md), [specification v0.5](Futures-ITI-Signal-HMM-Research-Baseline-C0-C4/Specification-v0.5.md) and [plan v0.7](Futures-ITI-Signal-HMM-Research-Baseline-C0-C4/Plan-v0.7.md). Historical verification reports and fitted artifacts retain those hashes. Their 92 passing tests do not certify the new requirements. All revised implementation stages R0–R5 are Not started; this document revision changes no code, model or trading data.

| Implement now | Deferred; not a first-round gate |
|---|---|
| Source/indicator qualification needed for honest replay; episode labels; complete HMM forward/backward/EM; outcome head; numerical tests; pilot unseen-data report | New actors, distributed contracts, NATS/MessagePack integration, production persistence/migrations, Rust UI, live shadow, operational load/backpressure qualification and service restarts |
| Local deterministic files, artifact save/load, simple run parameters and split manifest | Dedicated holdout-access services, report-release infrastructure, deployment/CI changes, economic recovery services and broker connectivity |
| Initial probability/entry-signal comparisons when scores warrant investigation | Executable-fill economic backtest, fees/margin simulation and a production probability-led trigger |

The [previous extended design](Futures-ITI-Signal-HMM-Design-v0.10-Extended-Scope.md), [extended specification](Futures-ITI-Signal-HMM-Research-Specification-v0.3-Extended-Scope.md) and [extended plan](Futures-ITI-Signal-HMM-Research-Implementation-Plan-v0.2-Extended-Scope.md) are historical later-scope references. Their operational gates do not block this first round. Their links retain historical context and may point to documents whose current revisions have advanced. Current [research specification](Futures-ITI-Signal-HMM-Research-Specification-v0.1.md) and [implementation plan](Futures-ITI-Signal-HMM-Research-Implementation-Plan-v0.1.md) follow this core-first scope.

## 2. Reconstruct trustworthy observations and outcomes

Use actual ES contract ticks, qualified calendar/session and roll boundaries. Do not mix ES/MES, back-adjusted prices or fabricated emulator fills into market evidence. A bounded complete-data pilot is sufficient to debug the engine; a full year is not a prerequisite for the first mathematical implementation. Record dataset hashes, source/calculation versions, tick size and ordered observation IDs.

| Input | Definition |
|---|---|
| Five-minute ATR(14) | Actual positive threshold δ captured at genuine DC, frozen for that wave. Latest eligible five-minute ATR separately normalizes EMA gaps. |
| Five-minute EMA20/50/200 | Periods count five-minute closes, not days; existing SMA-seeded EMA update. All three require 200 valid bars or equivalent verified checkpoint history. |
| One-minute ADX14/+DI/−DI | OHLC Wilder ADX, first ready after 28 bars; adjacent ready ADX change after 29. Existing close-price/current-DX legacy ADX is not equivalent. |
| Time/availability | Completed bars only; bar close+1 second and availability<=event cutoff; simulated availability must be labeled, never claimed as recorded live timing. |

EMA(N) seeds from the first N closes, then advances by 2/(N+1)×(close−prior). ATR seeds with mean of 14 TR values and advances (13×prior+TR)/14; first TR=high−low, later TR=max(high−low,abs(high−prior close),abs(low−prior close)).

For OHLC ADX, UpMove=high−prior high, DownMove=prior low−low; positive strictly larger move wins DM, ties give both zero. Seed smoothed TR/+DM/−DM with sums of 14 transitions, then prior−prior/14+current. DI=100×smoothed DM/smoothed TR; zero TR gives both zero. DX=100×abs(+DI−−DI)/(+DI+−DI), zero if denominator zero. ADX seeds with the first 14 ready DX values, then (13×prior ADX+DX)/14. Never substitute the legacy producer under a new name.

Only valid completed non-provisional bars contribute. Missing is not Empty; do not invent OHLC or skip missing bars to manufacture adjacent ADX change. Five-minute features require the latest eligible scheduled interval; one-minute features may lag at most one interval, with adjacent valid ADX observations. Scheduled breaks do not count as missing intervals. Rewarm after unrecoverable gaps/contract changes. Warmup may precede prediction sessions.

Exclude new-frame initialization DCs from HMM observations and prediction episodes using detector provenance. The Daily tracker name is independent of indicator bar durations. Map canonical events explicitly:

| e | Event | Source enum |
|---|---|---|
| 0 | TrendDirectionChanged | 2 |
| 1 | TrendExtremeChanged | 1 |
| 2 | TrendReversalChanged | 3 |
| 3 | TrendOvershootExtended | 7 |
| 4 | TrendOvershootReversal | 8 |
| 5 | Trending | 0 |

Reject unknown modes/schema; ignore other non-predictor modes explicitly. Deduplicate source identity, not repeated values. All accepted non-bootstrap events—including terminal and post-resolution events—update sequence memory once. DC starts an episode without resetting the HMM; session/contract/gap segments reset it. Offline output must preserve exact order; no queues/distributed checkpoint service are needed.

For s=+1 up/−1 down, virtual opening=P0 at genuine DC; E starts at P0. Update E to highest/lowest fresh tick. Initial distance D=δ; latch D=δ/2 once s(E−P0)>=δ/2. Stop=E−sD, ratcheted without loosening; trigger when s(price−stop)<=0. Call the existing stop calculation with stable virtual identity and populated DailyFuturesEntry; never its legacy 10-point fallback. Evaluate virtual timestamps under the replay clock and record configured freshness (default 30 seconds). DC ATR lineage must meet existing positive/finite/contract/UTC/<=630-second usability checks.

Success is the first final detector OvershootExtended, requiring structural extreme and BandLevel=s(price−P0)/δ strictly >1. Preserve existing branch/band asymmetry: up-wave pre-overshoot moves can be Trending; down-wave extremes/reversals can advance stored anchors before overshoot. Exactly ±δ is not success. Use the actual detector, not a symmetric price-touch approximation. Nearest projected next favorable extension is found by independently testing cloned post-current detector state on the tick grid; no search events are persisted. Bound up search beyond max(P0+δ,extreme+0.20δ,current price), down below min(P0−δ,extreme−0.20δ,current price). Invalid projection makes the head unavailable.

Price/stop arithmetic retains source decimal and binary64 conversions without epsilon or artificial tick rounding. Stops can lie off-grid; audit long floor-to-grid and short ceiling-to-grid trigger levels separately. Stop updates occur on every tick even when no event is emitted. Resolve terminal conditions before producing an active forecast. No forecast at or after target/stop resolution enters training.

| First outcome | y |
|---|---|
| First qualifying extension before stop | 1 |
| Stop first, opposite DC first or session cutoff first | 0, with separate reason |
| Gap, contract roll, ambiguous order or incomplete history | Unavailable/censored; excluded from binary fitting |

Use [open,cutoff) sessions; expire before a cutoff tick. Keep first-extension identity fixed. A stop label 0 is not necessarily a cash loss, and a high success probability does not imply positive trade expectancy.

### 2.1 Two clocks and causal observation coverage

The **HMM clock** advances exactly once per accepted genuine ITI event, including terminal/post-resolution events for sequence continuity. The **outcome forecast clock** may advance on every real price tick while a genuine wave is unresolved. On a native-event tick, update indicators/stop/detector, resolve the old wave, create a new wave if this is a genuine eligible DC, advance the HMM once, then score any input-ready unresolved new/current wave. On a price-only tick, update eligible indicators, the per-tick stop and cloned projection, hold alpha unchanged and score the head. Never fabricate Trending events or repeat an HMM transition/emission to obtain more outcome forecasts. Terminal exclusion is per wave: no score is issued for the resolved old wave, but the same source tick can provide a valid initial DC score for a newly created wave. Keep terminal and forecast records distinct by wave ID/record role even when source identity/time coincide; snapshot deduplication is within a wave, not across these roles. Session cutoff still prevents starting/scoring a wave outside [open,cutoff).

Define SnapshotClock/v2 for fitting and primary evaluation as the deduplicated union of:

- Initial DC and all accepted preterminal ITI-event snapshots.
- The first real eligible tick in each UTC one-second bucket while the wave is active. Buckets containing no eligible tick remain missing; do not carry or invent a price. This is a sampling rule, not an extra timer-driven HMM update.
- The first causal entry, per wave and predicate, into target gap <= one tick, target gap <= two ticks, target distance <=0.10δ/0.25δ, and stop clearance <= one tick/two ticks/0.10δ/0.25δ. A jump directly to a terminal condition creates no preterminal sample in a skipped band.

Keep all matching reason flags on one source-row snapshot; do not duplicate its loss weight. Include repeated equal prices on different authentic source rows. Sampling cannot choose the last tick before a future exit, balance by future outcome, or use future extrema. Score every real preterminal tick in the selected full-wave audit examples; the fixed union bounds fitting/report density without losing genuine ITI events. Report both clocks and all missed/skipped-band counts.

Snapshot records retain source row/sequence/order, UTC event and availability timestamps, wave/segment, sampling reasons, last ITI ID/time/mode and HMM observation count, current raw indicators/context, last HMM emission inputs, alpha, current geometry, feature transforms/contributions/logit/p, and separately joined eventual outcome. A price-only snapshot uses the **last accepted event mode**, never a synthetic event symbol. Preserve both last-event interarrival time and current age since that event. Future labels or censoring cannot change an already input-ready forecast. Use source order to distinguish preterminal rows sharing the terminal timestamp.

## 3. HMM definition: parameters and observable vector

Initial research model K=3, hidden states S0/S1/S2. They are **unlabeled statistical states**, not preassigned bullish/bearish/profitable states. Interpret them only after inspecting fitted emissions, occupancy and transitions. Viterbi/argmax state can be a diagnostic; never substitute it or alpha.max for the target probability.

| Parameter | Shape | Meaning |
|---|---|---|
| pi | K | Initial hidden-state probabilities per segment |
| A | K×K | A[i,j]=P(next hidden state j given current i), one transition per accepted event |
| E | K×6 | Event categorical probabilities |
| Q | K×5 | Market-context categorical probabilities |
| mu, variance | K×7 each | Diagonal Gaussian continuous-emission means/variances in training-standardized units |

Rows of pi/A/E/Q normalize to one; Gaussian densities are not probabilities bounded by one. Store state index order; do not independently reorder HMM states without also transforming the head. State permutations produce equivalent likelihoods when all corresponding parameters are permuted.

Market context c is StronglyBullish=0, StronglyBearish=1, RangeboundCandidate=2, Transitional=3, Unknown=4. Bullish requires five-minute EMA20>EMA50>EMA200, one-minute ADX>=25 and +DI>−DI; bearish is symmetric. ADX<20 is the ready weak-trend category; remaining ready cases Transitional; missing required context Unknown takes precedence.

Continuous x has this exact order:

1. direction s;
2. adx_1m=ADX/100;
3. adx_change_1m=(latest−adjacent preceding ready ADX)/100;
4. di_balance_1m=(+DI−−DI)/(+DI+−DI), zero only for two ready zero values;
5. ema_20_50_gap=(EMA20−EMA50)/latest eligible five-minute ATR;
6. ema_50_200_gap=(EMA50−EMA200)/same ATR;
7. elapsed=ln(1+seconds since previous accepted event), first segment event=0.

Fit each HMM dimension's mean/population SD on HMM-training data only; SD floor=1e−6. Transform x=(raw−mean)/SD. Unknown measurements have a false observation mask, not zero substitutes. A ready zero is a measured value. Binary direction as Gaussian and repeated/overlapping context factors are first-round approximations to diagnose, not proven independence.

Keep K=3, D=7 and this emission contract unchanged for the next comparison. EMA state is represented by stack/gaps, not individual EMA slopes. ADX measures strength; DI balance supplies direction and ADX change supplies strengthening/weakening. On price-only snapshots these **current head indicators** can differ from the stamped last HMM emission inputs; alpha remains the last causal event-clock state. The HMM is still unsupervised and must not receive wave-success labels. Inspect direction-dominated state saturation and repeated-context redundancy through the fixed direct/no-memory comparisons before claiming sequence value.

## 4. Emission likelihood and stable forward filtering

For state j and observation (e,c,x,mask):

    b_t(j) = E[j,e_t] × Q[j,c_t] × product over observed d of Normal(x_td;mu_jd,var_jd)
    log Normal(x;mu,v) = −0.5 × (log(2*π*v) + (x−mu)^2/v)
    log b_t(j) = log E[j,e_t] + log Q[j,c_t] + sum observed log Normal(...)

Here π is the mathematical constant, distinct from the initial-state vector named pi. A masked continuous dimension contributes log likelihood 0 (factor 1). Unknown context is the explicit categorical value 4. Invalid nonfinite measured values are rejected/masked with a reason. The full outcome head returns unavailable until all its required features are valid.

Forward update, first event:

    unnormalized_1(j)=pi[j]×b_1(j)
    c_1=sum_j unnormalized_1(j)
    alpha_1(j)=unnormalized_1(j)/c_1

For later events:

    prior_t(j)=sum_i alpha_(t−1)(i)×A[i,j]
    unnormalized_t(j)=prior_t(j)×b_t(j)
    c_t=sum_j unnormalized_t(j)
    alpha_t(j)=unnormalized_t(j)/c_t
    sequence log likelihood=sum_t log(c_t)

Implement log-sum-exp: log prior_j=LSE_i(log alpha_previous_i+log A_ij); log numerator=log prior+log b; subtract LSE of numerators before exponentiating. This is mandatory for long sequences; raw products are a tiny-fixture reference only. Impossible/nonfinite normalization returns ModelNumericalFailure, never a default high probability. pi can contain zero (log −infinity); trained smoothed A/E/Q remain positive.

Auxiliary directly HMM-generated forecast:

    P(next event=e | history)=sum_j (sum_i alpha_t(i)×A[i,j])×E[j,e]

Check all six next-event probabilities sum to one. This marginal is not P(extension before moving stop); intermediate events, price path and horizon matter.

## 5. Backward recursion and Baum–Welch fitting

For each independent training segment of length T, using forward scales above:

    beta_T(i)=1
    beta_t(i)=sum_j A[i,j]×b_(t+1)(j)×beta_(t+1)(j)/c_(t+1)
    gamma_t(i)=normalize_i(alpha_t(i)×beta_t(i))
    xi_t(i,j)=normalize_(i,j)(alpha_t(i)×A[i,j]×b_(t+1)(j)×beta_(t+1)(j))

Use equivalent log-domain recursions in actual implementation. gamma is a training posterior using the entire training segment; it is never an input to live/held-out prediction. alpha alone supplies scored features. No transition counts cross session/contract/gap segment boundaries.

Aggregate expected counts over training segments r. With pseudocount a=1:

    pi_new[i] = mean_r gamma_r,first(i)
    A_new[i,j] = (sum_(r,t<T) xi_rt(i,j)+a)/(sum_(r,t<T,k) xi_rt(i,k)+K*a)
    E_new[j,e] = (sum_(r,t) gamma_rt(j)*1(event_rt=e)+a)/(sum_(r,t) gamma_rt(j)+6*a)
    Q_new[j,c] = (sum_(r,t) gamma_rt(j)*1(context_rt=c)+a)/(sum_(r,t) gamma_rt(j)+5*a)
    W_jd = sum_(r,t) gamma_rt(j)*observed_rtd
    mu_new[j,d] = sum gamma*observed*x / W_jd
    var_new[j,d] = max(1e−4, sum gamma*observed*(x−mu_new)^2/W_jd)

If W_jd=0 retain that dimension's prior parameters and flag the absence. Use updated mu for variance. pi has no additional pseudocount; initialize uniform and estimate from segment starts. HMM training is event-weighted; episode weighting belongs to the supervised head.

Training defaults: K=3, seeds [11,29,47]; uniform initial pi/A; E/Q rows initialized Dirichlet(1); continuous means from three distinct seeded complete training observations, initial standardized variance 1. Pin PRNG/library versions and selected row IDs. Insufficient complete seed rows yields ModelFitFailed.

Optimize J=observed sequence log likelihood+sum log(A entries)+sum log(E entries)+sum log(Q entries), corresponding to the declared count pseudocounts under variance constraints. Log J, raw likelihood, parameter deltas and row checks each iteration. Stop after five consecutive abs(delta J)/max(1,abs(previous J))<=1e−6; reject relative decrease>1e−8 or nonfinite parameters; cap at 200 iterations and mark unconverged runs. Select converged seed with highest per-event J, smaller seed on ties within 1e−10; no valid seed means no fitted model. Do not call a larger training objective evidence of trading advantage.

The standard discrete HMM forward/backward and expected-count structure is documented in [Rabiner's original HMM tutorial](https://www.cs.cmu.edu/~durand/03-711/Readings/Rabiner89.pdf). The mixed emissions, priors, features and target model here are explicit research choices and extensions, not claims made by that paper.

### 5.1 Frozen held-out synthetic learning test

HMM-T05 must demonstrate **unseen predictive learning**, not merely an increasing training objective. Use SyntheticLearning/v1 with K=3,D=1; reduced dimension is an explicit test configuration, not the seven-dimensional market model. Ground truth:

    pi=[0.40,0.35,0.25]
    A=[[0.90,0.05,0.05],[0.05,0.90,0.05],[0.05,0.05,0.90]]
    E=[[0.55,0.10,0.10,0.10,0.10,0.05],
       [0.05,0.55,0.10,0.10,0.10,0.10],
       [0.10,0.10,0.55,0.10,0.10,0.05]]
    Q=[[0.60,0.10,0.10,0.10,0.10],
       [0.10,0.60,0.10,0.10,0.10],
       [0.10,0.10,0.60,0.10,0.10]]
    mu=[−3,0,3]; variance=[0.25,0.25,0.25]; all continuous values observed

Generate 40 independent training segments of 100 events and 20 held-out segments of 100 events. Reset each segment's initial state from pi; do not connect transitions across segments. Generator seeds are 73013 for training and 91009 for held-out data, independent of trainer seeds [11,29,47]. Use a pinned unsigned-64 xorshift64* generator: state ^= state>>12; state ^= state<<25 modulo 2^64; state ^= state>>27; output=state*2685821657736338717 modulo 2^64. Uniform u=((output>>12)+0.5)/2^52 lies strictly in (0,1). Sample categoricals in ascending category order by cumulative probability. Sample one Gaussian using sqrt(−2 ln u1)*cos(2πu2), discarding the second Box–Muller output.

Draw order per segment: initial-state uniform, then event uniform, context uniform, two Gaussian uniforms and (except at the last event) next-state uniform. Gaussian draws are in raw D=1 units; fit the common mean/SD transform on training only and reuse it for held-out data and both comparators. Generate/pin file hashes before trainer debugging; never change seeds, ground truth, segment counts or data to rescue a failed learner.

Fit the declared EM procedure on training only; select its seed by training J only. Score held-out segments by forward log likelihood, resetting pi each segment; neither penalization terms nor hidden truth labels enter this metric. Let ell=model total held-out log likelihood / 2,000 events. Require both comparisons:

- ell(fitted)−ell(untrained)>1e−6 nats/event. Untrained comparator: uniform pi/A/E/Q, standardized Gaussian mean 0/variance 1; no fitting to held-out data.
- ell(fitted)−ell(no-memory)>1e−6 nats/event. No-memory comparator shares fitted E/Q/Gaussians but uses pi=omega and every A row=omega, where omega_j=(training posterior occupancy_j+1)/(4,000+3). Compute occupancies from a final training-only forward/backward pass. This isolates the benefit of learned transitions from emissions alone.

Hidden states may be retained for diagnostic inspection only; the trainer receives observations/masks, never the generated hidden truth. Correcting mathematical implementation defects against this frozen fixture is allowed; changing data/settings to rescue a failed learner is not. Store all likelihoods/differences, row checks, convergence status and fixture hashes. A nonconverged model or either failed comparison fails this controlled learning test; do not tune against held-out fixture results. Parameter/emission recovery remains a diagnostic allowing label permutation, not an exact finite-sample requirement. This deterministic synthetic acceptance does not claim a market edge or impose its likelihood margin on real trading data.

## 6. Outcome model: probabilities throughout an unresolved wave

The target remains first native extension before the carried stop/opposite DC/cutoff. Input-ready preterminal snapshots can be forecast even if their later label is censored; only resolved, available binary labels enter fitting/metrics. Alpha is a statistical state distribution, not the success probability. Closeness to the target is a conditional geometry hypothesis to test, not permission to force high outputs.

### 6.1 Retained Linear22/v1 comparison

The following 22-column feature definition and arithmetic are retained for baseline reproduction. Its original 1/N weighting, five-lambda grid and **DC-only selection** describe the completed C0–C4 experiment only. Revised fitting/selection use sections 6.3 and 9.1; the old rule is not normative for R0–R5.

Use this exact head vector h (22 columns, excluding intercept):

1. alpha[S0], alpha[S1]; omit alpha[S2] because they sum to one;
2. five event indicators for e=0,1,2,3,4; Trending e=5 is reference;
3. raw s in {−1,+1};
4. stop_distance=s*(price−stop)/locked δ;
5. target_distance=s*(projected next eligible extension−price)/locked δ;
6. stop_tightened in {0,1};
7. favorable_excursion=s*(E−P0)/locked δ;
8. time_remaining=clip((cutoff−event time)/(cutoff−session open),0,1);
9. adx_1m, adx_change_1m, aligned_di_balance=s*raw di_balance;
10. both normalized EMA gaps;
11. four context indicators for c=0,1,2,4; Transitional c=3 is reference.

Entries 1–11 above are groups, yielding 22 stored scalar columns in the listed order. Standardize the nine continuous geometry/indicator columns (stop distance, target distance, excursion, time remaining, ADX, ADX change, aligned DI, two EMA gaps) on head-training data only; scale floor 1e−6. Keep alpha, one-hot, s and binary latch unscaled. Store this separate transform with its exact column names. Unknown full-head requirements produce null score/reason, not a zero probability; the unused Unknown-context coefficient remains regularized rather than enabling a missing-input shortcut.

    z_t = beta0 + sum_m beta_m*h_tm
    p_t = sigmoid(z_t) = 1/(1+exp(−z_t))

Compute stable sigmoid by sign: z>=0 uses 1/(1+exp(−z)); z<0 uses exp(z)/(1+exp(z)). Log saturated outputs for inspection; do not manipulate coefficients to produce attractive p. Preserve the original numeric score and finite logit; do not clip probabilities for reporting. Compute evaluation log loss directly from the logit using the label-conditional stable formula in section 9.1.

For N eligible snapshots in one wave, weight each w=1/N, so every fitted wave contributes total weight one. Minimize:

    L = sum_n w_n*[log(1+exp(z_n))−y_n*z_n]/sum_n w_n + lambda/2*sum_m beta_m^2
    gradient_m = sum_n w_n*(p_n−y_n)*h_nm/sum_n w_n + lambda*beta_m
    gradient_intercept = sum_n w_n*(p_n−y_n)/sum_n w_n

Use stable softplus for the loss, evaluated as softplus(−z) when y=1 and softplus(z) when y=0 to avoid subtractive cancellation. The equivalent stable residual is −sigmoid(−z) when y=1 and sigmoid(z) when y=0. Require both training outcome classes. Fit with L-BFGS, gradient-infinity tolerance 1e−6/max 1,000 iterations; reject nonconvergence. Lambda candidates [0.001,0.01,0.1,1,10], chosen on validation **DC-anchor Brier** with one equally weighted initial numeric forecast per genuine wave, then DC-anchor log loss, then larger lambda for metric ties within 1e−10. Use the same predeclared, resolved-label/input-ready validation anchor cohort for every converged lambda and both models. Never substitute a later score for a missing initial score. If no usable anchors exist, return InsufficientValidation; do not silently select on later snapshots. Do not fit an extra calibrator in the first round.

Baselines: (a) prior head-training wave success rate with Laplace (successes+1)/(waves+2); (b) regularized direct-feature logistic model omitting both alpha columns but retaining all other head columns and adding raw DI balance and elapsed, so it sees the HMM's direct observable information without sequence filtering. Use the same partitions/weights/selection; baseline raw-DI/elapsed transforms fit head-training only. This stronger comparator is an explicit refinement from the older extended documents. Report whether HMM sequence memory adds value beyond these observations and geometry.

For Linear22/v1 on SnapshotClock/v2, event indicators mean last accepted event, the direct comparator's elapsed input remains that event's interarrival value, and current indicators/geometry plus held alpha are used on price-only ticks. This extension must have its own schema/version and native-event parity test. Original frozen fitted outputs remain historical references, not newly fitted v2 results.

### 6.2 GeometryLogRatio/v2 research candidate

For every unresolved snapshot require dS=s(price−stop)/δ>0 and dT=s(projected next eligible extension−price)/δ>0. Reuse the native projection; never replace it with a symmetric P0±δ touch. Define:

    r = ln(dS) − ln(dT)
    r_std = (r − training_mean_r) / training_SD_r
    z = b + a*r_std + sum beta_j*v_std_or_unscaled_j + c0*alpha[S0] + c1*alpha[S1]
    p = stable_sigmoid(z),  with a >= 0

Compute the two logs separately; do not divide then log or add an arbitrary epsilon. The shared vector v has exactly 22 columns in this order:

| Zero-based columns | Values |
|---|---|
| 0–4 | Last-event indicators e=0,1,2,3,4; Trending reference |
| 5–8 | s, tightened, favorable_excursion, time_remaining |
| 9–13 | Current ADX/100, ADX change/100, aligned DI balance, two latest-ATR-normalized EMA gaps |
| 14–17 | Current context indicators c=0,1,2,4; Transitional reference |
| 18–21 | Current raw DI balance, last-event interarrival ln(1+seconds), event age ln(1+seconds since last accepted event), is_ITI_event |

Fit G-only with [r_std] (1 feature), G-direct with [r_std,v0..v21] (23), and G-HMM with [r_std,v0..v21,alpha0,alpha1] (25), excluding intercept. The 11 continuous transforms for G-direct/G-HMM are r plus v7,8,9,10,11,12,13,18,19,20. Other columns remain unscaled. No separate dS/dT terms or interactions are admitted in this revision: they could defeat the declared conditional geometry constraint. No individual EMA-slope search is added.

The nonnegative a makes p nondecreasing with stop clearance and nonincreasing with target gap **holding all other inputs fixed**. It may learn a=0 when supported by validation; do not impose a positive minimum to manufacture responsiveness. With a>0 and bounded other inputs, the mathematical fixed-context limits approach 1 as dT→0 and 0 as dS→0. Those limits are not empirical claims for a discrete market: target resolution is native-event based, projection/stop/context can move, finite time remains, and the minimum executable target gap is often a tick. No active forecast is issued at dS<=0 or resolved target; observed 0/1 is recorded separately. Whole-wave predictions need not be monotone in time.

The simple distance share dS/(dS+dT) is an optional labelled geometry reference under static-barrier assumptions, never an automatic forecast/fallback for the real moving-stop/native-detector task. A pure first-passage price model would require a new declared generative process. G-only and the references are useful controls, not proof that HMM contributes.

### 6.3 Revised fitting and comparisons

Rate uses the Laplace-smoothed training-weighted frequency (sum(w*y)+1)/(sum(w)+2). Each eligible wave has total training mass one, so this equals (successful fitted waves+1)/(fitted waves+2). It has no lambda and uses the same paired training cohort; retain its finite constant logit for evaluation.

Use the section 9.1 phase-balanced training weights and fit **weighted population** means/SDs with those same training weights; SD floor remains 1e−6. Fit each family's transforms on its training set only. Retain stable label-conditional loss/residual, unpenalized intercept and lambda/2 times every other coefficient squared, including a. The frozen lambda grid is [0.000001,0.00001,0.0001,0.001,0.01,0.1,1,10]. This extends the old grid toward weaker regularization but retains constant/strong-shrinkage controls. No grid change is allowed after inspecting the new test.

For G families use deterministic projected gradient with Armijo backtracking: zero initial coefficients, initial step 1 per iteration, halve at most 60 times, accept L(Proj(theta−step*g)) <= L(theta)+1e−4*g·(candidate−theta), project only a to [0,infinity). Stop when ||theta−Proj(theta−g)||_infinity<=1e−6, cap 10,000 iterations, reject nonfinite/failed search/nonconverged fits. This is a convex constrained logistic objective in the fixed feature basis. Check the active-bound KKT condition independently; a negative unconstrained gradient at a=0 cannot be declared converged. Legacy linear families retain L-BFGS/1,000 iterations/1e−6 gradient tolerance. Different optimizers must agree on small unconstrained-equivalent fixtures.

Freeze the candidate bank before fresh test access: historical rate; refitted L-direct and L-HMM; G-only; G-direct; G-HMM; and G-no-memory. The last uses the same fitted HMM emissions but resets event prior to smoothed training occupancy at **each genuine event**, then holds that emission-only posterior between events; fit its head on its own matching training features. This avoids mistaking extra geometry/current-indicator information for sequence memory. All comparisons share structural input-ready cohorts and paired metrics; report broader baseline-only coverage separately. HMM seed choice remains training J only. Do not average heads across differently indexed HMM fits.

Log coefficient norms, a, objective/gradient/KKT, saturation, intercept-only p, full p quantiles, within-wave variation, and fixed-input swaps of alpha/EMA/ADX/geometry. Separate partial sensitivity tests from naturally co-changing trajectories. An almost-flat model is a diagnostic result, not an arithmetic failure; it cannot support a dynamic-usefulness claim merely because fits/tests pass.

## 7. Computed three-state example: likelihood to trade-outcome probability

This supplied-coefficient example verifies the historical head arithmetic only. It is not a fitted GeometryLogRatio/v2 prediction or evidence of real-market calibration.

This is a **fixed mathematical test fixture**, not trained market evidence. Reduced continuous dimension D=1 tests mixed-emission arithmetic; real model D=7. All numbers and coefficients are deliberately supplied. The resulting 67.53%/72.80% values are computed fixture outputs, not favorable performance claims.

    pi=[0.5,0.3,0.2]
    A=[[0.80,0.15,0.05],[0.15,0.75,0.10],[0.10,0.20,0.70]]
    E=[[0.40,0.025,0.025,0.025,0.025,0.50],
       [0.20,0.1625,0.1625,0.1625,0.1625,0.15],
       [0.10,0.20,0.20,0.20,0.20,0.10]]
    Q[:,StronglyBullish]=[0.50,0.30,0.20]
    Other four Q categories in each row share its remaining mass equally.
    mu=[0,1,−1], variance=[1,1,1]

At a genuine upward DC P0=5808, δ=8, the first event is e=0, c=StronglyBullish, standardized ADX fixture x=0.5. At a later Trending price 5811, e=5, same context, x=0.8. For example raw ADX 28→31 with HMM-training mean=0.23/SD=0.10 for ADX/100 gives these standardized values. The other production inputs are not hidden inside this reduced test; they are outside its D=1 configuration.

| Quantity | DC at 5808 | Trending at 5811 |
|---|---|---|
| Prior state probabilities | [0.5000000000,0.3000000000,0.2000000000] | [0.6934468845,0.2410139596,0.0655391560] |
| Gaussian densities | [0.3520653268,0.3520653268,0.1295175957] | [0.2896915528,0.3910426940,0.0789501583] |
| b=event×context×Gaussian | [0.07041306535,0.02112391961,0.002590351913] | [0.07242288819,0.01759692123,0.001579003166] |
| Scale c_t | 0.04206177894085091 | 0.05456601637618248 |
| Filtered alpha | [0.8370195832,0.1506635250,0.0123168919] | [0.9203791941,0.0777242677,0.0018965382] |

For a separate head-composition fixture, head transforms are identity, all other required head inputs are supplied but their coefficients zero, and:

    z=−0.2 + alpha[S0] −0.5*alpha[S1]
             +0.4*stop_distance −0.3*target_distance +0.2*aligned_di_balance

| Quantity | DC | Trending |
|---|---|---|
| Effective stop | 5800 | 5803 |
| stop_distance | (5808−5800)/8=1 | (5811−5803)/8=1 |
| target_distance | (5816.25−5808)/8=1.03125 | (5816.25−5811)/8=0.65625 |
| aligned DI | 0.4 | 0.5 |
| z | 0.7323128206840561 | 0.9846420603118591 |
| sigmoid(z) | 0.6753125998264115 | 0.7280283308904112 |

A subsequent pullback illustrates a **falling computed score**, not a forced favorable forecast. Continue the fixture to Trending at 5809, standardized ADX=−0.2 (raw ADX 21 under the same scaler), context=Transitional and aligned DI=0.1. E remains 5811, stop=5803, stop_distance=0.75 and target_distance=0.90625. The same fixed model gives prior=[0.7481516493,0.1967293875,0.0551189632], b=[0.02444016837,0.005097383943,0.005793831055], alpha=[0.9325675557,0.0511449852,0.0162874591], z=0.7551200630826901 and p=0.6802933103026851, down from 0.7280283308904112. State S0's posterior actually rises while the final outcome score falls: geometry and the fitted head matter, so alpha[S0] cannot be called the success probability. If price then hits 5803 before extension, publish observed label 0 with no new active forecast; that stop outcome does not rewrite earlier fixture probabilities.

Here the state mixture, projected remaining distance and DI input jointly change the score. These chosen weights do not establish the direction of a fitted real model's response. The computed pullback and stop-first branch provide the adverse example; observed terminal 0/1 must never be scored as forecasts.

## 8. Deterministic replay examples for the target and stop

All paths assume fresh ordered ticks, P0=5808, locked δ=8, band=1.6 and tick=0.25. These are detector/stop fixtures, not HMM probability claims.

| Path | Prices | Effective stops | Resolution |
|---|---|---|---|
| Up success | 5808,5811,5809,5812,5814,5816,5816.25 | 5800,5803,5803,5808,5810,5812,5812.25 | First extension at 5816.25; label 1. |
| Down success | 5808,5805,5807,5804,5802,5800,5799.75,5798.25 | 5816,5813,5813,5808,5806,5804,5803.75,5802.25 | 5799.75 emits no event; first extension at 5798.25; label 1. |
| Up failure branch | Up-success prefix through 5814, then 5812,5810 | Prior stop=5810; remains 5810 | Equality at 5810 resolves label 0. |
| Down failure branch | Down-success prefix through 5802, then 5804,5806 | Prior stop=5806; remains 5806 | Equality at 5806 resolves label 0. |

Up-wave Trending preserves the stored extreme; thus 5816.25 can qualify against extreme 5808 despite being only 0.25 beyond the previous Trending price. Down-wave earlier extremes update the stored extreme: after 5800, 5799.75 is beyond δ but insufficient band movement; 5798.25 qualifies. At 5812/5804 the favorable half-δ move tightens immediately; reversals never restore the wider distance.

## 9. Revised training, selection and fresh evaluation

The completed November 3–25, 2025 experiment and all subsequently inspected sessions are development evidence for this revision. Keep an inspection registry identifying dates, purpose, what was exposed and prior strategy reuse. The previous test cannot be relabelled fresh after feature, sampler or selection changes. Choose new complete calendar blocks by availability before examining their outcome distributions; if no suitable uninspected block exists, report UnseenDataUnavailable and continue independent development/numerical work without claiming new predictive evidence.

Use at least three predeclared forward-chaining development folds. Each has an earlier HMM-training prefix, a strictly later head-training block and a later validation block. Validation blocks are disjoint; a previous fold's validation may enter a later fold's training only after its labels are available. Every fit has its own training-only transforms and matching HMM/head state index identity. Purge unavailable/censored labels at each fitting cutoff; all snapshots of one wave stay together. The final test is outside every development fold.

After selecting family/lambda, use a predeclared final refit recipe: fit the HMM on a locked prefix strictly earlier than all final head-fitting sessions; fit each eligible family's frozen champion head/transforms on the same locked later development pool, including prior development-validation sessions if declared. Generate those features with this same fixed HMM. Never refit/reorder the HMM after head fitting. All labels must be available before the final test begins. Freeze source/split hashes, sampler, weighting, overall winner, every champion's independently selected lambda, transforms, seeds and cohort definitions before evaluating the test once. No operational services or full-year prerequisite is introduced.

### 9.1 Exact validation and pilot metric contract

The original DC-only rule is retired for revised research. Define PhaseBalanced/v2 on structurally input-ready snapshots with known, available binary labels. An initial DC forecast is an anchor; later means strictly after its **source row/order**, including a later row at the same timestamp. Never substitute a later snapshot for a missing initial anchor.

For later snapshots use four disjoint geometry cells, computed without labels: BothNear (dS<=0.10 and dT<=0.10), TargetNear (dT<=0.10 and dS>0.10), StopNear (dS<=0.10 and dT>0.10), Interior (both >0.10). Distances are normalized by locked δ. In a wave with K nonempty later cells, each cell receives mass 1/K and each of its N rows weight 1/(K*N). The wave has later mass one, regardless of duration, tick density or repeat band crossings.

For head training, allocate half the wave's weight to its numeric DC anchor and half to its phase-balanced later rows when both exist. If only one exists, allocate its full weight to that part and record the missing part; if neither exists exclude the wave explicitly. Thus each eligible fitted wave has total weight one. Do not class-balance by eventual result or oversample successful boundary visits. All families use the same paired rows/weights; model numerical failure invalidates the candidate/fold rather than deleting hard rows from its cohort.

These are **research-weighted estimates**, not automatically calibrated real-tick conditional probabilities. K and row counts depend on the completed wave path, although forecast inputs remain causal. This changes the fitted population without inserting future values into features. Example: two otherwise identical Interior records with labels 1/0 receive masses 0.5/1 if the successful wave also visits a second cell; their weighted rate is 1/3 versus the equal-record rate 1/2. Preserve phase balancing as the declared research training/selection objective, and independently assess calibration on the actual all-real-tick forecast clock below. Do not claim raw p is an empirically calibrated market probability from phase-weighted results alone; no test-fitted calibrator or automatic correction is allowed.

Report distinct panels on resolved-label numeric forecasts:

| Panel | Cohort and weight |
|---|---|
| DC anchors | The initial numeric forecast at each genuine DC; w=1 per eligible wave. |
| Phase-balanced later (primary) | SnapshotClock/v2 preterminal rows after DC, with per-wave/cell weights above. A wave with none contributes no later score. |
| Legacy later (secondary) | Same later rows, conventional 1/N per wave; report separately for weighting diagnostics. |
| Native ITI later (secondary) | Genuine-event later snapshots only, 1/N per wave; isolates changes due to clock/sampling. |
| RealTick/v1 (mandatory probability audit) | Every structurally input-ready real preterminal tick, including valid initial DC scores, in all admitted validation/test sessions/waves; w=1 per authentic source-row/wave forecast, without per-wave/cell renormalization. This includes ticks outside SnapshotClock/v2. |

RealTick/v1 estimates performance under the declared policy of scoring each real tick while a wave is unresolved and inputs are ready. Longer/higher-tick-rate waves therefore contribute more mass. This policy's target is P(first extension before stop/opposite DC/cutoff | causal feature representation, ready unresolved real-tick observation in admitted sessions), distinct from a phase-balanced pseudo-population. Forecast all input-ready ticks including subsequently censored waves for coverage; only available binary labels enter metrics. Apply the same Brier/log-loss/fixed-bin calibration and paired session bootstrap to RealTick/v1. Report it alongside, not merged with, the two primary selection panels; it does not change lambda selection. Stream exact per-session metric/bin sums and per-wave ranges if storing every tick is too large; retain source counts/hashes and selected complete traces. Repeated session bootstrap occurrences multiply those sums without renormalizing waves. First-qualifying boundary calibration uses actual ready ticks, not only union samples; count one record per wave/predicate and label this separate cohort.

For each validation fold compute S_Brier=0.5*Brier_DC+0.5*Brier_PhaseLater and S_LogLoss=0.5*LogLoss_DC+0.5*LogLoss_PhaseLater. Select on the equal-fold mean S_Brier, then mean S_LogLoss, with ties within 1e−10. A fold missing either primary panel gives InsufficientValidation for selection, not silent reweighting. For ties across families use the predeclared simplicity order Rate, G-only, L-direct, G-direct, L-HMM, G-no-memory, G-HMM; within a family prefer larger lambda. Report every family/lambda's DC, phase-later, conventional-later and per-fold metrics, convergence and coefficient norms, not just the winner. No validation penalty terms enter these metrics.

A candidate is eligible only if it converges and produces finite valid forecasts on the complete common cohort in **every** required fold. Any failed fold excludes that candidate from all-fold selection; never average only its successful folds. A structurally empty required primary panel invalidates the experiment's selection as InsufficientValidation, irrespective of family. If panels are valid but no candidate survives, return NoEligibleCandidate. Within each family select its champion using the same all-fold score/tie rule and its own lambda; then select the overall winner from those champions. Freeze and refit every eligible family champion, including Rate and the G-direct/G-no-memory controls when eligible, and evaluate each frozen model once on the same fresh records. Never copy the HMM head's lambda to a control or choose a fresh-test winner. A failed final winner refit is FinalRefitFailed with no fallback/reselection; a failed control refit is ComparisonUnavailable and prevents its dependent contribution claim without invalidating otherwise valid winner predictions.

Joint scoring, the frozen grid in section 6.3 and the whole candidate bank replace the old DC-only decision; do not quietly reselect the old examined test's best later candidate. A strongly regularized or flat model may still win. Record that outcome honestly, with dynamic-usefulness unproven. No coefficient, positive slope minimum, probability threshold or distribution width may be adjusted to make predictions look favourable.

Compute paired comparisons on identical records within each panel. A baseline's broader standalone coverage may be shown separately. Input-ready forecasts whose labels are censored remain in traces/coverage but not binary metrics. Terminal records contain observed results, not artificial 0%/100% preterminal forecasts. An optional pooled panel must declare its weights and must not replace the two primary panels.

    W=sum_i w_i
    Brier=sum_i w_i*(p_i−y_i)^2 / W
    softplus(a)=max(a,0)+ln(1+exp(−abs(a)))  [use log1p]
    loss_i=softplus(−z_i) if y_i=1, else softplus(z_i)
    LogLoss=sum_i w_i*loss_i / W

Retain each model's finite z alongside p and compute LogLoss from z; no epsilon clipping is used. A historical-rate baseline r=(successes+1)/(waves+2) uses z=ln(r)−ln(1−r), evaluated with log1p. Thus z=1000,y=0 has loss approximately 1000, and z=−1000,y=1 likewise; a rounded p of 0 or 1 cannot cap the loss artificially. Nonfinite logits are numerical failures, not clipped predictions.

Calibration uses exactly ten bins [0,0.1),[0.1,0.2),...,[0.9,1], including p=1 in the last bin. For each nonempty bin b:

    W_b=sum weights in bin
    pbar_b=sum w_i*p_i/W_b; ybar_b=sum w_i*y_i/W_b
    ECE=sum_b (W_b/W)*abs(pbar_b−ybar_b)

Use the same panel weights for Brier, LogLoss, reliability and ECE. Report raw forecast counts, distinct waves, distinct sessions and weighted mass per bin; never merge/delete an unfavorable or sparse bin. Empty bins stay visible as empty; W=0 yields InsufficientEvidence, not zero metrics. Small-bin results are descriptive, not a reliable-calibration claim.

Retain the legacy 1/N fixture: wave A has (p=0.2,y=0,w=0.5) and (p=0.8,y=0,w=0.5); wave B has (p=0.9,y=1,w=1). Expected W=2, Brier=0.175, LogLoss=0.5108256237659907, ECE=0.30. It does not alone test PhaseBalanced/v2.

New independent phase fixture: wave A (y=0) has two TargetNear rows p=0.2,0.8 with weights 0.25 each and one Interior row p=0.6 with weight 0.5; wave B (y=1) has one StopNear row p=0.1 with weight 1. Expected W=2, Brier=0.58, LogLoss=ln(5)=1.6094379124341003, ECE=0.725. Give their DC anchors p=0.3,y=0 and p=0.7,y=1: DC Brier=0.09, DC LogLoss=−ln(0.7); joint scores are 0.335 and 0.9830564281864164. Duplicate an identical row within one cell: splitting its weight must not change the result. Check geometry cell equalities, missing cells, missing DC/late panels, source-order ties and all fixed-bin/logit extremes independently.

For first-round uncertainty, resample whole test sessions with replacement 2,000 times using metric seed 20261129, carrying paired model/baseline records. Each repeated block is a distinct occurrence: retain original within-wave weights and never deduplicate repeated sampled IDs. Recompute pooled weighted metrics and use linearly interpolated 2.5th/97.5th percentiles for descriptive intervals. With fewer than two sessions, report InsufficientUncertainty rather than a confidence interval. These intervals are exploratory, not the archived confirmatory gate.

Calibration bins are fixed, not chosen from test performance. Cohort reports recompute their declared panel weighting within each cohort; phase-later reports use nonempty cells after that cohort's input-only filter. Publish within-cohort counts and masses. Additional high-p thresholds must be frozen on development data before test access. The historical p>=0.70 cohort remains a reference, not a required output or model-selection target. Report lower probabilities, empty cohorts and all unselected waves too.

Required local outputs:

- A version-2 local artifact containing HMM parameters/transforms and event-clock semantics, selected family/dimensions/constraints, every head transform and coefficient, SnapshotClock/v2 and PhaseBalanced/v2, fold/refit/test manifests, inspection registry, source/calculation hashes and seeds. Reject v1/v2 schema confusion; keep old artifacts reproducible against their archived baseline.
- Training trace per seed: raw likelihood, penalized objective, convergence/failure, occupancy, transition matrix, emission summaries, variance floors, missing-feature rates and numeric warnings.
- Separate event-clock and outcome-snapshot traces: sampling reasons, last event identity/age/count, held versus advanced alpha, current versus last-emission indicator provenance, geometry, all contributions/z/p or unavailable reason, and separately joined outcomes. Include post-resolution events for HMM continuity but no active target forecast.
- Pilot report: all eligible/excluded/censored waves; DC and later-snapshot Brier/log loss/calibration; historical/direct baseline comparison; coverage; high-p bucket count/success rate versus baseline; direction/EMA/ADX cohorts with insufficient-evidence labels.

### 9.2 Training support and snapshot balance

Expand development data by a predeclared availability rule, not by cherry-picking successes or only boundary-touching waves. Initial planning targets are at least 1,000 resolved head-fitting waves over at least 20 sessions with at least 100 successes and 100 failures overall. For each directional near-target/near-stop support claim, target at least 50 distinct waves over 10 sessions in the corresponding <=0.10δ region; separately count <=one-tick and <=two-tick support. These are research evidence targets, not precision guarantees, mandatory class balance inside each band, or blockers to writing/testing the mathematics. Below-target fits are ExploratoryOnly and affected calibration claims are InsufficientSupport. Publish actual numbers rather than claiming that a large tick count supplies many independent examples.

Inventory all four phase cells, absolute/normalized distance bands, direction, EMA alignment, ADX <20/20–25/>=25, strengthening/weakening, latch, time remaining and terminal reasons. Report distinct waves/sessions, success/failure counts, raw snapshots, training-weight mass and missing/skipped-band fractions. No selective deletion of quiet, adverse, late-session or failed waves. The fixed union plus per-wave/cell weights avoids losing rare proximity observations to the ITI band cadence or overwhelming them with millions of correlated ticks. It does not create observations in a band the actual price path jumped over.

The fresh test block is fixed by dates before test-outcome/support inspection; an initial planning target is 20 complete sessions. Do not extend a test until desired counts or favourable results appear. Report actual unsupported regions and descriptive uncertainty. Larger studies or additional regions use a newly frozen experiment, not another look at the same test.

### 9.3 Dynamic response, calibration and HMM contribution

Audit complete, predeclared wave selections: first chronological up/down success/failure cases with ready inputs, plus the already inspected November-24 examples as regression/development cases. Show every real preterminal tick forecast for those cases, native-event markers, clock/boundary samples, current EMA/ATR/ADX/DI, alpha, locked threshold, moving stop/target, probability/logit and observed terminal tick. Resolve before scoring; stop hits without an ITI event must remain visible. Never choose examples solely for a pleasing curve.

Test conditional geometry response with alpha/current context/other v inputs fixed, and separately test physically replayed paths where indicators, projection and stop can co-change. No general rule requires p to rise on every favourable tick, higher ADX to help a countertrend wave, or p to approach certainty one tick from a moving native target. Compare predictions with observed first-snapshot-per-wave band outcomes and phase-weighted calibration; do not count repeated visits as independent trials. Range/quantile and coefficient-sensitivity diagnostics must distinguish a legitimate base-rate winner from unsupported dynamic-prediction claims.

Include rate, geometry-only, direct, full-HMM and no-memory comparisons, conditional/trajectory calibration and paired session-bootstrap uncertainty. Claim HMM incremental value only when the augmented model provides repeatable gains over its matched direct and no-memory controls on fresh evidence. A better geometry sampler/head alone is not evidence for HMM memory. Retain No demonstrated advantage/Insufficient evidence when appropriate; never force profitable state labels or attractive probabilities.

### 9.4 Frozen exploratory conclusion rules

Use epsilon=1e−10 for metric comparisons. For a frozen family champion M versus control C, define gain as score(C)−score(M). **RepeatableGain(M,C)** requires positive joint-Brier gain >epsilon in at least ceil(2F/3) of F required development folds and positive equal-fold mean joint-Brier gain >epsilon, plus positive fresh joint-Brier and fresh RealTick/v1 Brier gains >epsilon. Fresh joint and RealTick log loss must each be no worse than control within epsilon. Every comparison uses that family's independently selected frozen lambda, all required folds and paired common records; no available-fold averaging. Report panel-specific gains, descriptive paired uncertainty and calibration even when this Boolean rule passes. It is a predeclared exploratory rule, not a significance, economic-value or reliable-calibration guarantee.

Define each eligible wave's probability range as max(p)−min(p) over its RealTick/v1 records, requiring at least two ready ticks. Use one equally weighted range per wave on the common resolved-label cohort. An exactly constant model or median range <=0.01 receives **NoDynamicUsefulness**; 0.01 means one percentage point, not a minimum score or training constraint. With no eligible ranges return InsufficientDynamicEvidence instead of calling a model flat. Publish range quantiles/counts and censored-wave ranges separately. These rules never alter fitted coefficients or select lambda.

The overall winner can receive Favorable exploratory signal only if it is not NoDynamicUsefulness, satisfies RepeatableGain(winner,Rate), and the final head-fitting global support targets in section 9.2 plus at least 20 fresh complete sessions are met. Otherwise report No demonstrated advantage when the required supported comparisons are valid but fail; missing support/controls/panels/uncertainty evidence gives Insufficient evidence. Record technical, support, variation and statistical statuses separately, so a flat model can still be technically correct. A boundary-specific claim additionally needs that directional band's support target; unsupported bands retain InsufficientSupport. Passing these rules does not certify calibration: report RealTick and boundary reliability as observed, with limitations.

Report HMM incremental value separately for the frozen G-HMM champion, even when another family wins overall. It requires the same global head-fitting and >=20 fresh-session support as the overall conclusion, and RepeatableGain(G-HMM,G-direct) **and** RepeatableGain(G-HMM,G-no-memory), plus a nonflat G-HMM. Missing either control gives Insufficient evidence; valid supported comparisons failing the rule give No demonstrated advantage. Geometry-only gains or a wider probability range cannot substitute. Do not change epsilon, the two-thirds rule, the one-percentage-point diagnostic or the support interpretation after fresh access.

Probability-led entry remains the intended follow-on: compare first p>=tau signal with native strict signedMove>0.25×δ (25%, not 0.25%) and a common normalized preterminal wave-side comparison. For this round report signal timing/no-entry counts only if justified; no invented fills or cash P&L. Preserve native audit differences (extension-time entries/retries), DC-carried stop semantics and side alignment when later economic research is authorized. A complete quote-based economic backtest is deferred.

## 10. Correctness tests: prove the model, not just the plumbing

HMM-T01–08 below retain the C0–C4 baseline contract. Revised requirements override their old selection/clock assumptions; passing the historical suite alone cannot close the following new tests.

| Revised test | Required independent evidence |
|---|---|
| R-T01 Clocks and sampling | Same-tick old-wave terminal/new-DC forecast with distinct wave/role records; native-event alpha advances once; real price-only ticks hold alpha and refresh current head inputs; event age differs from interarrival; terminal-before-score, no-event stops, source-order ties, bucket/boundary union deduplication and jumped bands are correct. Future-label mutation leaves earlier forecasts unchanged. |
| R-T02 Data and folds | Inspection registry rejects reused test periods; complete-session admission, readiness, outcome availability, whole-wave purge, three forward folds and final refit chronology prevent leakage. Count waves/sessions and missing support without outcome-based sampling. |
| R-T03 Geometry and fitting | Independent log-ratio/sigmoid values, 1/23/25 feature orders, weighted transforms/loss/gradients, projected Armijo/KKT convergence including a=0, nonconvergence, serialization and finite extremes; conditional monotonicity with other inputs fixed. |
| R-T04 Weighting and selection | Check research-weighted versus RealTick estimands, the 1/3 versus 1/2 counterexample, all-tick streaming/explicit parity, any-fold exclusion and independent family champions; independently reproduce both section 9.1 fixtures, cell boundaries and duplicate-weight invariance; missing-panel failure, common cohorts, equal-fold joint scores, family/lambda tie order and all-candidate reporting. |
| R-T05 Probability oracles | Native direction-specific initial-trigger parity; independent static-barrier and finite-horizon moving-stop/native-detector calculations below, with up/down paths, latch transitions, jumps and terminal-before-score; distinguish model misspecification from arithmetic errors. |
| R-T06 Contribution and wave reports | Matched direct/full/no-memory cohorts; controlled alpha/EMA/ADX/context perturbations, physical paths and full-tick examples; expected neutrality of alpha in direct heads, state-permutation parity, band calibration and no-event terminal visibility. |
| R-T07 Reproducibility and claims | Frozen section 9.4 rules with equality/empty/support cases, missing or failed control and final-refit failure without reselection; version-2 round-trip parity, isolated reruns, hashes/provenance, unchanged historical artifacts, all exclusions and support flags, fresh-test lock and honest dynamic-usefulness/HMM-contribution conclusions. |

For a reduced independent static-barrier fixture, use a fair unit random walk on integer positions 0..8 with absorbing failure at 0 and success at 8, unlimited horizon. Solve the tridiagonal hitting equations independently: p(i)=i/8. Identity-transform r=ln(i)−ln(8−i), intercept 0 and slope 1 must reproduce these probabilities. This is a deliberately simplified arithmetic oracle, not a market prior or a claim about moving stops.

For a finite-horizon oracle, start at a genuine DC at 100 with locked threshold 2, band 0.4 and quarter-point ticks; enumerate all 2^12 paths for 12 steps, with up-step probabilities 0.35, 0.50 and 0.65 for each wave direction. Pin initial native trend to the tested direction, mode DC, trend price/extreme/reversal/intrinsic price/band anchor all 100 and genuine non-bootstrap provenance. Direction-specific (down trigger, up trigger) is (98,100) for up and (100,102) for down, matching native Enrich at a genuine DC; do not initialize both directions with (98,102). Virtual E=100, latch=false and initial stop=98 for up/102 for down. Use valid constant ATR=2 lineage, one-second fresh source steps within the same session and cutoff immediately after step 12; process step 12 before horizon expiry. No indicator or trained HMM is needed for this target oracle. Use the pinned native asymmetric detector and carried stop/latch semantics of sections 2 and 8; cutoff without extension is failure. Compare exact path-mass sums with an independently written backward dynamic program over the sufficient detector/stop state and remaining steps. Neither oracle calls the learned head, training code or the other's recursion; independently review native transition transcription. This verifies the probability target and identifies candidate approximation error; it does not require a fitted logistic head to equal that process or impose monotonicity on co-changing market inputs.

| Test | Independent evidence required before the core is considered working |
|---|---|
| HMM-T01 Parameter/emission checks | Row sums/dimensions, positive variances, scalar Gaussian hand values including density>1, masks versus genuine zeros, invalid normalization rejected. |
| HMM-T02 Exact likelihood oracle | Enumerate all K^T hidden paths for tiny K=2/3,T<=4 fixtures without calling forward/backward; use separate prefix enumerations for alpha and full paths for gamma/xi, matching sequence likelihood and posteriors. |
| HMM-T03 Forward numerics | Original two-state fixture below plus computed three-state example; scaled/log-domain parity, long sequence underflow resistance, event-after-terminal update once. |
| HMM-T04 EM updates | Fixed expected-count hand fixtures for pi/A/E/Q/mu/variance, updated-mean variance, masks/zero W, pseudocounts and variance floor; objective trace/nonconvergence and reproducible seeds. |
| HMM-T05 Synthetic learning | Frozen SyntheticLearning/v1: train 40×100 events with seed 73013; hold out 20×100 with seed 91009; require >1e−6 nats/event predictive improvement over both uniform untrained and training-occupancy no-memory comparators. Seed selection uses training J only; parameter recovery remains permutation-aware diagnostic. |
| HMM-T06 Head mathematics | Stable sigmoid/softplus at extremes, weighted loss, analytic gradient versus independent finite differences, intercept unpenalized, both classes required, feature order/save-load, identical DC-anchor lambda selection, stable unclipped-logit evaluation, panel weights/fixed calibration bins and no-alpha baseline. |
| HMM-T07 Labels/causality | Four stop paths, seed exclusion, strict band inequalities, no-event stops, cutoff/roll/gap censoring, ATR freeze/latest-gap denominator, indicator readiness, future-data mutation and split purge. |
| HMM-T08 Pilot reproducibility | Fresh local rerun gives matching semantic outputs under pinned inputs/seeds; original versus reloaded artifact inference agrees; no test-based tuning, fixed metric panels/bins, session-block uncertainty, all counts and negative results retained. |

Numeric tolerances on deterministic fixtures: row/alpha sums within 1e−12; likelihood/posterior/score agreement absolute 1e−10 (use appropriate relative comparison for extremely small raw likelihoods, compare log likelihood directly); finite-difference gradient agreement within 1e−5 with step 1e−6 on nonsaturated small fixtures. Long sequences must use finite log likelihood, not a nonzero raw product. No universal real-data posterior or convergence target is invented.

Original categorical regression fixture: pi=[0.6,0.4], A=[[0.8,0.2],[0.3,0.7]], E=[[0.5,0.1,0.1,0.1,0.1,0.1],[0.1,0.3,0.2,0.15,0.15,0.1]]. After event 0, alpha=[15/17,2/17]; next-event probabilities=[337,129,107,96,96,85]/850. Other emissions are disabled in this categorical-only fixture. The mixed fixture in section 7 tests context and Gaussian factors explicitly.

## 11. Revised implementation order and research decision

C0–C4 are completed historical work, retained unchanged. Revised stages are R0 baseline/contracts; R1 causal snapshots/data/folds; R2 constrained heads and joint selection; R3 independent probability oracles and contribution diagnostics; R4 frozen fresh evaluation and complete-wave reports; R5 reproducibility and independent closure. All are Not started. The current plan defines dependencies, tests and phase gates. Independent mathematical work can continue while external data acquisition is blocked.

Revised technical completion requires the retained engine checks, R-T01–07 and a reproducible report. Evidence targets below support thresholds do not prevent mathematical implementation, but fresh evaluation cannot be represented as complete using inspected data. Report technical status, data support, dynamic usefulness and incremental HMM value separately. Statistical conclusions remain Favorable exploratory signal, No demonstrated advantage or Insufficient evidence. A flat base-rate winner may be valid yet receive NoDynamicUsefulness; neither a trained file nor a large probability proves predictive value.

No actor/service/UI/operational-readiness requirement may delay these core steps. Keep outputs local and isolated; never write development trading data or send orders. Later integrations require a separate requested scope after the model has earned further investigation.

## 12. Source references and current status

- [Detector and initialization](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesItiSignal/Command/Model/FuturesItiSignalCompute.cs).
- [Trailing-stop model](../../TomasAI.IFM.Domain.Trade/Futures/Position/Plan/Model/FuturesTrailingStopModel.cs).
- [EMA accumulator](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesEmaSignal/Command/Model/FuturesEmaAccumulator.cs) and [ATR accumulator](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesAtrSignal/Command/Model/FuturesAtrWilderAccumulator.cs).
- [Legacy ADX calculation that cannot substitute for OHLC ADX](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesAdxSignal/Command/Model/FuturesAdxSignalCompute.cs).
- [Existing quarter-threshold entry rules](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/TradeSelection/Model/DailyFuturesEntryRules.cs).

This revision updates documentation only. The existing C0–C4 library, runners, tests and fitted artifacts remain unchanged; revised R0–R5 code/tests/training have not started. No production support or trade trigger is authorized. The new document fixtures specify independent evidence for future implementation and do not claim newly passing tests.
