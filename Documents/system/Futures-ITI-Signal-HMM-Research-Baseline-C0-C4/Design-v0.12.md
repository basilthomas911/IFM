# Futures ITI Signal HMM — First Research Implementation

Draft v0.12 · 2026-11-29 · Core model research only; no code implemented

## 1. Research question and scope precedence

Can a correctly implemented HMM extract useful information from ITI sequences, five-minute EMA state and one-minute ADX/DI, improving the probability estimate of **first OvershootExtended before the carried trailing stop and session expiry**?

This revision makes the model engine the first deliverable. Implement one deterministic offline C# research runner using local input files, in-memory calculation and file artifacts. First prove the mathematics, then inspect unseen real-data predictions. Favorable means **higher observed success frequency in prospectively selected high-probability cohorts**, with useful calibration and improvement over a strong non-HMM comparator. It does not mean forcing high numbers or choosing only successful waves. A correct model may show no useful advantage.

Architecture is explicitly **HMM plus supervised outcome head**. The HMM supplies sequence-state probabilities; a regularized logistic head maps those probabilities and current geometry to the requested target outcome. The HMM's auxiliary next-event probabilities are calculated directly by the HMM. The target/stop probability is not described as a pure HMM first-passage calculation. Direct HMM first-passage modeling would require a separate model for price/stop dynamics and is outside this round.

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

## 6. Outcome model: the requested probability

The supervised target y is the replayed episode outcome, not a hidden-state label. Only unresolved event snapshots receive a later known binary y. The HMM is fitted without these labels; its filtered alpha on later head-fitting sessions is joined with contemporaneous geometry. A high posterior for S0 is not itself a success probability.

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

## 7. Computed three-state example: likelihood to trade-outcome probability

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

## 9. First-round training, pilot and outputs

First run tiny deterministic fixtures, then a bounded real-data pilot. Choose a complete contiguous dataset window based on availability, not observed success, record it before examining evaluation outcomes and allow sufficient earlier indicator warmup. Split chronologically by whole sessions/waves into HMM-training, subsequent head-training/validation and later untouched pilot test. Record exact boundaries. Fit HMM/scalers only earlier; fit head only on available resolved prior labels. All snapshots of one wave stay together; no backward-smoothed or future indicator input enters a prediction.

The first pilot need not satisfy the previous full-year folds, 1,000-wave sample gate, operational services or economic winner thresholds. Small samples may establish arithmetic/replay correctness, not reliable predictive edge. Publish all counts and uncertainty. Preserve the older six-month/one-month/final-month protocol as a later confirmatory study; do not claim the exploratory pilot has passed it. If a test set has already guided a choice, it is validation thereafter, not a fresh test; any revised method needs new unseen data.

### 9.1 Exact validation and pilot metric contract

Regularization selection uses the **DC-anchor panel only** as defined in section 6, even though the head is trained with episode-balanced event snapshots. Select lambda independently for the full model and direct baseline using the same anchor cohort, lambda grid and tie rule. Do not use training penalty terms in validation/pilot metrics. No initial anchor means no DC result; do not replace it with a later forecast.

Report two distinct primary panels on resolved-label numeric forecasts:

| Panel | Cohort and weight |
|---|---|
| DC anchors | The initial numeric forecast at each genuine DC; w=1 per eligible wave. |
| Later snapshots | Numeric nonterminal forecasts strictly after DC; if a wave has N such forecasts, each gets w=1/N. A wave with none contributes no later score. |

Compute paired model/baseline comparisons on identical records within each panel. A baseline's broader standalone coverage may be shown separately. Unavailable/censored/terminal records do not enter numeric metrics and must remain in coverage/exclusion counts. An optional all-snapshot panel must be labeled separately and recompute 1/N using all its eligible nonterminal forecasts; never pool it into the DC or later panel.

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

Independent metric fixture for the later-snapshot panel: wave A has (p=0.2,y=0,w=0.5) and (p=0.8,y=0,w=0.5); wave B has (p=0.9,y=1,w=1). Use logits ln(p)−ln(1−p). Expected W=2, Brier=0.175, LogLoss=0.5108256237659907 and ECE=0.30. Distinct waves=2, forecasts=3; these counts are not interchangeable. Also test bin boundaries p=0,0.1,0.9,1, empty panels and logits ±1000 with both labels. This fixture verifies formulas, not market calibration.

For first-round uncertainty, resample whole test sessions with replacement 2,000 times using metric seed 20261129, carrying paired model/baseline records. Each repeated block is a distinct occurrence: retain original within-wave weights and never deduplicate repeated sampled IDs. Recompute pooled weighted metrics and use linearly interpolated 2.5th/97.5th percentiles for descriptive intervals. With fewer than two sessions, report InsufficientUncertainty rather than a confidence interval. These intervals are exploratory, not the archived confirmatory gate.

Calibration bins are fixed by this design, not chosen from test performance. Additional high-p thresholds/cohorts must be fixed from training/validation and recorded before the test; their counts/metrics use explicitly named panels and the same within-cohort 1/N rule. Report lower/unselected probabilities too. No threshold change may be used to improve an already inspected test report.

Required local outputs:

- One model file containing pi/A/E/Q/mu/variance, HMM/head scalers, exact feature/vocabulary order, head coefficients, seeds/versions and source/split hashes; save/load parity is required, no production database needed.
- Training trace per seed: raw likelihood, penalized objective, convergence/failure, occupancy, transition matrix, emission summaries, variance floors, missing-feature rates and numeric warnings.
- Event trace: IDs/time, raw/standardized observations/masks, log emissions, prior/alpha, geometry, head contributions/z/p or unavailable reason and separate eventual label/reason. Include events after resolution for sequence continuity, never future labels in input vectors.
- Pilot report: all eligible/excluded/censored waves; DC and later-snapshot Brier/log loss/calibration; historical/direct baseline comparison; coverage; high-p bucket count/success rate versus baseline; direction/EMA/ADX cohorts with insufficient-evidence labels.

Calibration bins are the fixed ten bins in section 9.1; any additional high-p selection thresholds/cohorts must be fixed using training/validation before the pilot test. Report low-probability and unselected waves too. Repeat-context/context-removal diagnostics can explain overconfidence, but do not expand a search until a favorable test result appears. A useful-looking result is a hypothesis for the later confirmatory study, not authorization for entry execution.

Probability-led entry remains the intended follow-on: compare first p>=tau signal with native strict signedMove>0.25×δ (25%, not 0.25%) and a common normalized preterminal wave-side comparison. For this round report signal timing/no-entry counts only if justified; no invented fills or cash P&L. Preserve native audit differences (extension-time entries/retries), DC-carried stop semantics and side alignment when later economic research is authorized. A complete quote-based economic backtest is deferred.

## 10. Correctness tests: prove the model, not just the plumbing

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

## 11. Implementation order and first-round decision

1. Verify parameter/emission/forward oracle fixtures before connecting market replay.
2. Implement backward/expected counts/EM and demonstrate exact tiny-case and synthetic correctness.
3. Build minimal causal input/episode replay by reusing detector/stop/EMA/ATR code and qualifying OHLC ADX; produce label/observation files.
4. Fit earlier HMM then later head/baselines; save/reload complete artifacts and reproduce per-event trace.
5. Evaluate the locked unseen pilot and inspect whether high-p waves have favorable observed outcomes beyond the direct baseline. Report no advantage if that is what the data shows.

First-round completion requires HMM-T01–08 technical evidence and a reproducible pilot report, not positive performance. Statistical usefulness is a separate conclusion: Favorable exploratory signal, No demonstrated advantage or Insufficient evidence. Neither a trained model file nor a large p value proves predictive value.

No actor/service/UI/operational-readiness requirement may delay these core steps. Keep outputs local and isolated; never write development trading data or send orders. Later integrations require a separate requested scope after the model has earned further investigation.

## 12. Source references and current status

- [Detector and initialization](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesItiSignal/Command/Model/FuturesItiSignalCompute.cs).
- [Trailing-stop model](../../TomasAI.IFM.Domain.Trade/Futures/Position/Plan/Model/FuturesTrailingStopModel.cs).
- [EMA accumulator](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesEmaSignal/Command/Model/FuturesEmaAccumulator.cs) and [ATR accumulator](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesAtrSignal/Command/Model/FuturesAtrWilderAccumulator.cs).
- [Legacy ADX calculation that cannot substitute for OHLC ADX](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesAdxSignal/Command/Model/FuturesAdxSignalCompute.cs).
- [Existing quarter-threshold entry rules](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/TradeSelection/Model/DailyFuturesEntryRules.cs).

This revision updates documentation only. No model library, runner, unit test, trained artifact, market backtest, production support or trade trigger is implemented. Mathematical examples are independently calculated document fixtures; future implementation must pass the specified tests. All first-round implementation milestones remain Not started.
