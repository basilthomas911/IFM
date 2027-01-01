# ES/Daily: construction of the four implemented strategies

**Document version:** 1.2  
**Verified against source:** 12 December 2026  
**Scope:** the current C# implementation, ES outright futures, Daily horizon, emulator execution.

This guide explains how the four strategies are assembled, what causes an entry or exit, how their shared filters work, and how a signal becomes a fully opened and closed trade through actors and event sourcing. It describes implemented behavior rather than proposing new rules.

Publication and assignment are separate from operational readiness. The four-policy bundle has been published and assigned, but Development is stopped and final restart/readiness verification remains unfinished. See [verification status](#13-verification-and-current-operational-status).

## Current afternoon policy adoption and qualification boundary

The adopted new-entry windows are Morning Bull/Morning Bear **09:30–11:00**, Afternoon Bull Fade **13:30–15:00**, and Afternoon Bear Extension **13:30–15:45 continuously**, in America/New_York, start inclusive/end exclusive and clipped by the session calendar. Regular flatten remains **15:45**, with the existing shortened-session cutoff. Morning Bear DD1750 and the selected Morning Bull stop policy are unchanged; no EMA exit is adopted.

The router evaluates at most one selected strategy. During 13:30–15:00, each afternoon candidate uses its own native DC/EMA clock: two qualifying candidates produce **AMBIGUOUS_SELECTION**, one visible routing error, zero workflow dispatches and zero orders. There is no invented priority. Confirmed open/pending financial ownership still takes precedence over new-entry selection; an existing position is managed by its owning strategy outside its entry window. Exits remain independent.

[The adopted raw-tick research study](D:/IFM/Backtesting/Research/afternoon-bull-1330-1500-bear-1330-1545-raw-2024-26-v1/report.md) reports **428 trades / $51,438.56 net** on 482 comparable sessions; 17 original exclusions remain excluded. All 73 Morning Bear trades are unchanged. Historical research skips conflicting same-observation offers (none occurred here); runtime ambiguity is an explicit routing error, not two dispatches. Research results are not Application/Development or financial admission evidence.

Current authoring uses `ES.Daily.EntryWindows.BullFade1330-1500.BearExtension1330-1545.v2`. Historical split publications remain readable without normalization. Bear signals and opportunity deadlines use the captured continuous window, normal TTL and flatten cutoff: 15:00 neither expires nor resets a continuous-window opportunity. A new immutable publication/configuration revision is required; old versions/hashes, prepared data and accepted package identities must never be rewritten. See [IN04 status and cold publication requirements](ES-Daily-IN04-Live-Source-Binding-Status-v1.md).

This current amendment governs older source-inventory descriptions below, including historical split windows, DD2000, 15:55 and legacy fanout labels. It does not relabel their original receipts as qualification of this changed candidate. Preserve DR1/SB1/V33/V8 and R24. Development and financial execution stay stopped; full crash recovery remains deferred.

## Selected research configuration — 31 December 2026

The selected research profile is **Morning Bear fully fixed, including DD1750; quarterly scaling for Morning Bull, Afternoon Bull Fade and Afternoon Bear Extension**. Its exact scale definition, per-strategy parameters, source limitations and qualification evidence are recorded in [Selected research configuration v1.0](ES-Daily-Selected-Research-Configuration-v1.0.md).

The selected study earned **434 trades / US$48,249.00** across the two raw-tick years, while the immutable all-fixed comparator above remains **428 trades / US$51,438.56**. This is a research selection only: it does not change this guide's application/deployment status, publications, assignments or financial admission. IN04 remains paused; Development remains stopped. No application implementation is authorized by the selection itself.

**Retained historical walkthrough:** The December 12 source walkthrough below is preserved for provenance. Its legacy actor paths and older numeric policies are not the current deployment contract; the current amendment and linked design govern adopted behavior.

## Contents

1. [Strategy comparison](#1-strategy-comparison)
2. [Common market inputs and ITI construction](#2-common-market-inputs-and-iti-construction)
3. [Morning bullish: guarded continuation](#3-morning-bullish-guarded-continuation)
4. [Morning bearish: ATR-qualified continuation](#4-morning-bearish-atr-qualified-continuation)
5. [Afternoon bullish EMA: short the upward extension](#5-afternoon-bullish-ema-short-the-upward-extension)
6. [Afternoon bearish: short continuation after extension](#6-afternoon-bearish-short-continuation-after-extension)
7. [Shared failure-conditioned pressure filter](#7-shared-failure-conditioned-pressure-filter)
8. [Capacity, consumption and conflicting signals](#8-capacity-consumption-and-conflicting-signals)
9. [From signal to order and closed position](#9-from-signal-to-order-and-closed-position)
10. [Parameter-set and catalog construction](#10-parameter-set-and-catalog-construction)
11. [Risk authorization, costs and financial results](#11-risk-authorization-costs-and-financial-results)
12. [Recovery and causal correctness](#12-recovery-and-causal-correctness)
13. [Verification and operational status](#13-verification-and-current-operational-status)
14. [Source map](#14-source-map)

## 1. Strategy comparison

**Bullish/bearish in these names identifies the EMA state at DC. It does not always identify the order side.** In particular, the afternoon bullish-EMA strategy opens a short.

All times below are America/New_York, including daylight-saving changes. An entry window includes its start and excludes its end. Positions may remain open after the entry window ends.

| Implemented kind | EMA stack at DC | Actual trade | Entry window | Trigger | Normal profit exit | Trailing protection |
| --- | --- | --- | --- | --- | --- | --- |
| `MorningBull` | EMA20 > EMA50 > EMA200 | Buy one ES | 09:30–11:00 | First eligible DC + 15% or 25% of locked threshold, selected by the monthly guard | Subsequent native upward extension on the bullish clock | One full locked threshold from actual fill, then from the best price |
| `MorningBear` | EMA20 < EMA50 < EMA200 | Sell one ES | 09:30–11:00 | DC − 50% of fixed 15 points, with signal-time ATR14 ≥10 | Subsequent native downward extension on the bearish clock | $2,000 peak-to-current marked-P&L drawdown |
| `AfternoonBullFade` | EMA20 > EMA50 > EMA200 | Sell one ES | 13:30–15:00 | First native upward extension of the eligible wave | Midpoint between DC price and extension signal price | One full locked threshold |
| `AfternoonBearExtension` | EMA20 < EMA50 < EMA200 | Sell one ES | 13:30–15:00 and 15:00–15:45 | First native downward extension of the eligible wave | 7.5 points below actual short fill | Fixed 15 points |

Common final exit cutoff: **15:55**, or **12:45 on shortened sessions**. The exchange calendar supplies the session-specific cutoff. The generic entry windows do not grant permission to trade beyond that cutoff or outside the actual market session.

Worked examples below assume the stated setup, valid source evidence, available shared capacity and successful independent workflow/risk checks; applicable H2 checks are assumed to pass unless a rejection is being illustrated. Their prices and fees are illustrative.

There is no separate 15:00–15:45 bullish-EMA entry policy in these current defaults. The additional late window belongs to `AfternoonBearExtension`.

The four policies share **one open ES contract at a time**, not one contract each. They do not use an HMM or the older trained logistic entry filter. The morning bullish guard is historical quantile calibration; the shared H2 filter is a deterministic rule over recent completed-wave context and current price/volume response.

## 2. Common market inputs and ITI construction

### 2.1 Instrument and units

The typed scope fixes:

- Root `ES`, outright `Future`, horizon `Daily`, currency USD.
- Tick size 0.25 points; cash multiplier $50 per point, therefore $12.50 per tick for one contract.
- Emulator broker environment and a maximum of one contract.
- Exact contract, account, fund and portfolio ownership. An ES signal cannot silently authorize NQ, MES, gold, oil or an options trade.

`Daily` is the strategy horizon. Its EMA stack and ATR inputs use **five-minute bars**, not daily bars.

### 2.2 Inputs and when they are used

| Input | Construction | Role |
| --- | --- | --- |
| Ordered ES trades | Actual price, size, event timestamp, source ordinal and source epoch | Advance detectors, detect crossings, build RTH VWAP and monitor positions |
| EMA20/50/200 | Warm, valid, completed five-minute observations | Classify and freeze wave membership at DC |
| ATR14 | Completed five-minute Wilder ATR | Set the bullish-clock threshold at DC; separately qualify morning bearish at its entry signal |
| RTH VWAP | Sum(price × size) / sum(size), starting at the first RTH source trade | Morning bullish guard feature, captured at DC |
| RTH opening price | First source trade at/after 09:30 | Morning bullish guard's normalized opening-to-DC movement |
| Previous down-leg path | Low and accumulated absolute price movement since that low | Morning bullish reversal-efficiency feature |
| Completed-second closes and volume | Causally completed seconds derived from raw trades | H2 relative activity and directional efficiency |
| Prior eligible session summaries | Matching clock/direction, resolved waves from up to five previous eligible sessions | H2 recent failure fraction |
| Previous six completed calendar months | Eligible morning guard feature rows, with a committed source fence | Monthly quantile calibration for morning bullish |

ATR true range is `max(high−low, |high−previousClose|, |low−previousClose|)`. The implementation seeds ATR with the mean of 14 true ranges and then uses `(previousATR × 13 + currentTR) / 14`.

ADX is not an entry feature for these four policies. VX futures are not used to calculate their explicit candidate thresholds or H2 decisions. Other platform feeds/indicators can still be required for application readiness, and the separate market-permission stage retains its own feed, quote and calendar checks.

### 2.3 Causality and frozen EMA membership

An observation must carry evidence that its completed EMA/ATR values were published no later than the source trade. Live admission checks the completed five-minute cohort, including a narrowly bounded publication-boundary allowance. It does not use a bar that finishes after the trade.

At each DC, the session freezes the EMA stack:

```text
Strongly bullish: EMA20 > EMA50 > EMA200
Strongly bearish: EMA20 < EMA50 < EMA200
Otherwise: not eligible for these strong-stack wave policies
```

The wave is followed to its outcome even if the EMA ordering later changes. The workflow's frozen-regime stage verifies the original DC evidence instead of relabelling it as a fresh EMA observation. Morning bearish additionally uses a separate, causal ATR snapshot at the entry signal.

A later EMA change alone does not close an established position.

### 2.4 Two independent clocks

Each qualified source frame advances two instances of the original asymmetric detector:

```text
Bull clock threshold input = max(current five-minute ATR14, 10 points)
Bear clock threshold input = 15 points
```

The bull clock also has downward waves; the bear clock also has upward waves. The names distinguish their threshold streams. Bullish strategies use upward waves on the bull clock; bearish strategies use downward waves on the bear clock.

The detector takes a new threshold at a DC and **locks it for that wave**. A later ATR update does not move the existing wave's threshold or its already committed trade geometry.

| Five-minute ATR at bullish DC | Locked bull-clock threshold |
| ---: | ---: |
| 8 | 10 |
| 12 | 12 |
| 20 | 20 |

Thus the 10-point rule is a **floor**, not a cap at 10. The bearish clock remains fixed at 15 even when ATR is much larger or smaller.

### 2.5 DC price, extension and original asymmetry

The DC price is the observed price that confirms the direction change, not the preceding high or low. The first detector initialization is excluded from tradable DC construction: creating a wave requires a direction-change observation and an existing prior detector state.

All four strategies pin `ES.ITI.OriginalAsymmetric.v1`. Its band size is 20% of the locked threshold. The downward branch advances structural low/reversal anchors before overshoot; the upward branch gates those structural updates on overshoot.

Native overshoot requires directional progress **strictly greater than one threshold**, and a native extension also requires the detector's structural extension condition. Consequently, touching `DC ± threshold` is not automatically a native extension.

The detector regression provides a concrete distinction with threshold 15:

- Upward DC at 100, then 103, 106, 109, 112, 115, 115.25: extension at **115.25**.
- Downward DC at 85, then 82, 79, 76, 73, 70, 69.75, 67: the original detector extends at **67**, an 18-point move. The symmetric control extends at 69.75.

The downward 18 points in that example is path-specific, not a universal replacement target. This is why the document distinguishes **native events** from an arithmetic threshold price.

## 3. Morning bullish: guarded continuation

**Policy:** `ES.Daily.MorningBull.GuardedEntry.v1`.

### 3.1 Setup

An eligible opportunity needs an upward DC on the bull clock during RTH, before 11:00, with a strongly bullish DC EMA stack. It also needs a preceding downward DC/path from which the guard's reversal context can be calculated. A wave that started before RTH cannot become a morning entry merely by crossing the entry level after 09:30.

Let `D` be DC price and `T` the locked threshold. The monthly guard chooses entry at `D + 0.15T`, at `D + 0.25T`, or skips the wave.

### 3.2 Four DC-time guard features

| Feature | Formula at upward DC | Interpretation |
| --- | --- | --- |
| ATR ratio | `ATR14 / T` | Whether the threshold is mostly ATR-driven or held up by its 10-point floor |
| Reversal efficiency | `(D − precedingDownPathLow) / accumulatedAbsoluteMovementSinceThatLow` | How directly price recovered from the preceding low; zero when variation is zero |
| VWAP distance | `(D − RTH_VWAP_at_DC) / T` | Stretch above/below RTH VWAP |
| RTH return | `(D − firstRthPrice) / T` | Movement from the RTH opening source trade to DC |

The path low is updated when a new lower price occurs, resetting accumulated variation there. Thereafter absolute successive price changes accumulate until another new low. These features are captured at DC; the guard does not continually replace them during the wave.

### 3.3 Monthly calibration and decision order

For each forecast month, the history actor calculates quantiles from the **six previous completed calendar months**. Eligible rows come from the morning bullish DC context, not all executed trades. The guard stores the calendar roster, source-history hash, calculation event and maximum evidence timestamp.

The fixed quantiles are:

- 40th percentile of ATR ratio.
- 40th percentile of reversal efficiency.
- 80th percentile of VWAP distance.
- 80th percentile of RTH return.
- 60th percentile of downside before first touching the 15% entry level.

Decision order:

```text
1. If VWAP distance > its Q80 AND RTH return > its Q80:
       skip this wave.
2. Otherwise, if ATR ratio >= its Q40 AND reversal efficiency >= its Q40:
       propose 15% entry.
   Otherwise:
       use 25% entry.
3. At the first touch of D + 0.15T, measure:
       downside = max(0, D − minimumPriceSinceDC) / T.
   If proposed entry was 15% and downside > its Q60:
       defer entry to 25%.
4. At the selected crossing, apply H2 and shared admission/capacity checks.
```

The stretch skip needs **both** conditions. Being above VWAP alone does not reject the trade; being below VWAP alone does not reject it either. This is not a simple “only buy above rising VWAP” rule, and a VWAP slope test is not part of the implemented guard.

Quantiles use linear interpolation compatible with the independent NumPy reference. They are historical cutoff calibration, not HMM probabilities or logistic risk scores. Automatic monthly renewal recalculates the guard for the next month while retaining the strategy/filter rules.

For orientation, the locally published December guard snapshot has rounded cutoffs `ATR Q40=0.6774`, `efficiency Q40=0.0406`, `VWAP Q80=0.6379T`, `RTH-return Q80=1.2450T`, `downside Q60=0.15T`. These are a dated publication's values, not universal constants.

### 3.4 Exits

The position starts with a full-threshold trailing distance, rounded upward to the ES price grid:

```text
L = ceil_to_0.25(T)
initial stop = actual long fill − L
running stop = highest price since fill − L
```

The stop never loosens. Normal profit exit is a subsequent **native upward extension on the bull clock**. The session cutoff and source-protection exits also apply.

The decision includes an arithmetic projected reference one tick beyond `D + T`. That reference supports entry/protection checks; it does not replace the native-event profit exit. A fill that has already passed the allowed target geometry can be immediately protected rather than treated as a valid fresh opening.

### 3.5 Worked example — illustrative prices and costs

Suppose `D=6000`, `T=12`, ATR=12, reversal efficiency=0.30, VWAP at DC=5998, and RTH opening price=5990. Against the rounded December cutoffs above:

- ATR ratio=1 and efficiency=0.30 qualify for the 15% route.
- VWAP distance=0.1667T and RTH return=0.8333T do not trigger the stretch skip.
- Downside before the first 15% touch is 0.10T, so entry remains 15%.

The arithmetic entry is 6001.80. The first qualifying quarter-point trade can be 6002.00. Suppose the actual long fill is 6002.25. Its initial trailing boundary is 5990.25; at a subsequent high of 6008 it rises to 5996.

Suppose the native extension occurs at 6012.25 and the actual closing fill is 6012.00. Gross P&L is `(6012 − 6002.25) × 50 = $487.50`. With an illustrative $10 total fee charge, net is $477.50.

If first-touch downside had instead been 0.20T, this same guard would have deferred to the 25% crossing at 6003.00. That decision uses information already observed at the first 15% touch.

## 4. Morning bearish: ATR-qualified continuation

**Policy:** `ES.Daily.MorningBear.ATR10.Drawdown2000.v1`.

### 4.1 Entry

Requirements:

1. Downward DC on the fixed-15 bear clock during RTH.
2. Strongly bearish five-minute EMA stack at that DC, frozen for the wave.
3. First qualifying crossing of `D − 0.50 × 15 = D − 7.5` during 09:30–11:00, before that wave's first extension.
4. The latest causal completed five-minute ATR14 **at the crossing** is at least 10.
5. Normal source, capacity, market-permission, composition and fund/risk authorization checks pass.

The ATR gate is **not ATR at DC**. A wave with DC ATR below 10 can qualify if its causal signal-time ATR is at least 10. The reverse can also happen.

This strategy does not use the morning bullish guard, the old logistic/VWAP classifier or H2 rejection. The common decision construction can record pressure context, but the morning-bearish branch explicitly sets entry acceptance from its own ATR rule before common admission/capacity checks.

The shared four-policy bundle still requires its published guard/history dependencies for activation. Not using those calculations as morning-bearish entry filters does not bypass bundle-level readiness requirements.

The original crossing is consumed if ATR is too low, capacity is busy or admission rejects it. A later ATR improvement does not create a second entry attempt on the same wave.

### 4.2 $2,000 trailing drawdown

Let:

- `E` = actual short fill price.
- `p` = current observed ES price.
- `c_open` = actual recorded opening commission.
- `M(p) = (E − p) × 50 − c_open` = marked P&L used by this policy.
- `H = max(0, all marks observed since fill)` = persisted high-water mark.

Exit when:

```text
H − M(p) >= $2,000
```

The equivalent short price boundary is:

```text
stop = E + (2000 − c_open − H) / 50
```

Before marked profit becomes positive, the boundary is slightly less than 40 points above entry because opening commission is already included. Once there is a positive peak, the boundary becomes **40 points above the best subsequent low**.

This is a trade-level peak-to-current drawdown. It is not the portfolio's drawdown, a stop measured from DC, or a rule that always realizes exactly −$2,000. Closing commission, execution gaps and actual closing fill can change realized results.

### 4.3 Other exits

The first subsequently observed native downward extension on the bear clock can close the trade. There is no fixed arithmetic price target stored for this policy. The final session cutoff also applies.

A new DC or EMA change alone is not an exit. The morning position monitor tests matching native extension events after entry; it does not store a requirement that an extension must belong to the original entry wave. Therefore the position can survive a direction change until a qualifying later extension, drawdown exit, session cutoff or protection exit occurs.

The crossing/pre-extension requirements are signal-time conditions. Execution can occur later. Unlike morning bullish's projected-price check, morning bearish has no stored arithmetic target and therefore no arithmetic “target already passed” opening check; its monitor uses eligible post-fill native events and the other protection rules.

### 4.4 Worked examples — illustrative prices and costs

Assume downward `D=6007.50`, threshold 15, signal-time ATR=11.5, a qualified bearish DC EMA stack and an actual short fill at 6000.00.

**Extension outcome:** on a stepped downward path, suppose the original detector's first extension is at 5989.50. If the actual closing fill is 5989.75, gross P&L is `(6000 − 5989.75) × 50 = $512.50`; subtract actual fees for net P&L.

**Drawdown outcome:** instead suppose price reaches only 5995 before reversing, without a native extension. For illustration use $5 opening commission and $5 closing commission:

| Observation | Price | Mark after opening commission | Peak mark | Trailing boundary |
| --- | ---: | ---: | ---: | ---: |
| Opening fill | 6000.00 | −$5 | $0 | 6039.90 |
| Favorable low | 5995.00 | $245 | $245 | 6035.00 |
| Rebound | 6020.00 | −$1,005 | $245 | 6035.00 |
| Drawdown boundary | 6035.00 | −$1,755 | $245 | 6035.00 |

At 6035, `245 − (−1755) = 2000`, so drawdown exit triggers. If the close actually fills there, gross P&L is −$1,750 and illustrative net is −$1,760 after both $5 commissions. The $2,000 measures deterioration from the peak, not the final loss from entry.

The initial 6039.90 boundary is not itself an ES tick. The implementation compares real quarter-point observations against it rather than pretending a fill occurs at that fractional price.

## 5. Afternoon bullish EMA: short the upward extension

**Kind:** `AfternoonBullFade`.  
**Policy:** `ES.Daily.AfternoonBull.ExtensionFade.v1`.

### 5.1 Setup and entry

Use an upward bull-clock wave whose DC occurred during RTH with a strongly bullish frozen EMA stack. At its **first native upward extension**, open a short if the extension occurs during 13:30–15:00 and H2 permits the fade.

The DC itself need not occur after 13:30; the extension entry must occur inside the window. Conversely, a wave whose first extension occurred before the window is already consumed for this first-extension opportunity. Later extensions of that wave do not create a new eligible first-extension entry.

This strategy bets on a retracement after an upward extension, despite the bullish EMA background. It does not buy that extension.

### 5.2 Target and stop

Let `D` be DC price, `S` the actual first-extension **signal** price, and `E` the eventual short fill:

```text
target = (D + S) / 2
L = ceil_to_0.25(locked bullish threshold)
initial stop = E + L
running stop = lowest price since fill + L
```

The target is halfway back through the **observed DC-to-extension excursion**. It is not universally `E − 0.5T`; extension overshoot and the difference between signal and fill matter.

The target comparison can use an off-tick midpoint. The trigger occurs on an actual trade that reaches or passes it; the subsequent closing fill is a separate execution fact.

H2 rejects this fade when recent failure context is active, relative activity is elevated and current upward pressure remains sufficiently efficient. The exact rule is in section 7.

### 5.3 Worked example — illustrative

Assume `D=6000`, `T=12`, first upward extension signal `S=6012.25` at 13:40, and actual short fill `E=6012.00`. The target is 6006.125 and the initial trailing boundary is 6024.00.

If the lowest price so far becomes 6008, the stop tightens to 6020. A trade at 6006.00 crosses the target. Suppose the closing fill is 6006.25: gross P&L is `(6012 − 6006.25) × 50 = $287.50`. Actual fees determine net P&L.

## 6. Afternoon bearish: short continuation after extension

**Kind:** `AfternoonBearExtension`.  
**Policy:** `ES.Daily.AfternoonBear.ExtensionShort.v1`.

### 6.1 Setup and entry

Use a downward wave on the fixed-15 bear clock, with an RTH DC and a strongly bearish EMA stack frozen at DC. Open a short at the wave's first native downward extension if H2 and normal admission permit it.

Entry windows are separately represented as 13:30–15:00 and 15:00–15:45. An opportunity signalled in the earlier window cannot remain valid across the 15:00 boundary; a late-window opportunity has its own 15:45 end. This prevents a delayed early-window execution from silently turning into a late-window entry.

This is a continuation trade after a downward extension. It differs from morning bearish in timing, entry event, target, stop and H2 usage. It does **not** inherit morning bearish's ATR ≥10 gate or $2,000 trailing drawdown.

### 6.2 Target and stop

```text
threshold = 15 points
target = actual short fill − 0.5 × 15 = actual fill − 7.5 points
initial stop = actual fill + 15
running stop = lowest price since fill + 15
```

The target is rebased to the actual opening fill, not the extension's signal price. A 15-point initial stop corresponds to $750 gross price risk for one ES before allowances and fees; a 7.5-point target corresponds to $375 gross price movement from the opening fill if execution occurs exactly at target.

H2 evaluates whether the last 30 seconds actually show effective downward progress when recent same-direction waves have frequently failed.

### 6.3 Worked example — illustrative

Suppose downward `D=6000`, threshold 15, a stepped path produces its first native extension at 5982 at 14:20, and the short actually fills at 5981.75.

- Target = 5974.25.
- Initial stop = 5996.75.
- If price reaches 5977 before target, the trailing boundary becomes 5992.
- If the target is observed and the actual close fills at 5974.50, gross P&L is `(5981.75 − 5974.50) × 50 = $362.50`, before actual fees.

## 7. Shared failure-conditioned pressure filter

**Policy:** `H2_FailureConditionedPressure`. It applies to morning bullish and both afternoon policies. Morning bearish uses its own ATR acceptance rule instead.

### 7.1 Recent failure context

Take the supplied, committed roster of up to five prior eligible sessions. Select resolved RTH waves matching the candidate's detector clock and wave direction:

```text
failure severity = resolved waves that did not reach first extension
                   ------------------------------------------------
                   all matching resolved waves
```

This is a recent failure **fraction**, despite the variable name “severity”; it is not dollar loss, maximum adverse excursion, or a continuously weighted failure magnitude. These are wave outcomes, not just filled trades or a subset selected by trade P&L.

Five eligible sessions and at least one matching resolved wave qualify this context. No larger fixed wave-count threshold is imposed. A wave unresolved at session end without extension is censored rather than automatically labelled a failure. A wave that reached extension can be resolved without waiting for another DC.

Known ineligible historical sessions can be skipped when constructing the roster. A required history receipt that is missing is a different condition: the implementation rejects missing expected evidence rather than inventing an empty session.

### 7.2 Current pressure inputs

Use only completed seconds available at the signal. The current partial raw-trade second is not added to the completed-second series until a later source observation establishes its completion.

```text
response window: (signal − 30 seconds, signal]
baseline window: (signal − 1830 seconds, signal − 30 seconds]

activity = (response-window volume / 30)
           ----------------------------------------
           (baseline volume / covered baseline seconds)

efficiency = waveDirection × (last response close − preceding close)
             -----------------------------------------------------
             sum of absolute successive close changes in response
```

Positive efficiency means progress in the wave's direction, including a downward wave. It is not simply “positive means bullish.” A zero-variation response has efficiency zero.

Baseline coverage must be at least 900 seconds to obtain an activity rate. The calculation tracks volume associated with gaps greater than 60 seconds; its share of response-window volume must be at most 5%. All relevant inputs must be finite and causally available.

Coverage here is an elapsed source-history span, not a requirement for an observed trade/bar in every second. The pressure calculation does not invent volume for empty seconds. Its response-window gap check is not a replacement for the platform's independent source/feed-health qualification.

### 7.3 Exact rejection rules

The two rejection branches activate only when **all** context prerequisites hold:

- Price/volume context qualified.
- Historical context qualified.
- Failure fraction **≥0.50**.
- Relative activity **≥1.0**.

Then:

| Trade type | Rule | Applied strategies |
| --- | --- | --- |
| Continuation: trade direction equals wave direction | Reject if efficiency **≤0.10** | Morning bullish, afternoon bearish extension |
| Fade: trade direction opposes wave direction | Reject if efficiency **≥0.50** | Afternoon bullish fade |

Examples: a continuation with failure fraction 0.60, activity 1.3 and efficiency 0.06 is rejected; at efficiency 0.25 it is kept. A bullish-wave short fade with the same failure/activity context is rejected at efficiency 0.70 but kept at 0.30.

If qualified context is unavailable, H2 records a visible baseline-fallback reason and retains the underlying strategy decision. This does **not** override a missing required session receipt, invalid indicator cohort, unready market feed or failed fund authorization. Those independent checks can still prevent entry.

H2 is an entry filter. It does not continuously move stops, change targets, or add re-entries after a position opens.

## 8. Capacity, consumption and conflicting signals

The session persists a capacity-owning decision ID. On a source frame:

1. Calculate all candidate decisions and policy-level acceptance.
2. Reject new accepted candidates if another decision already owns capacity.
3. If multiple candidates would otherwise be accepted simultaneously, reject the conflict rather than inventing a priority order.
4. Commit the accepted decision and its capacity claim before opening dispatch.

The opening preparation also checks that the emulator account has no nonzero ES position. Portfolio/fund risk authorization remains an additional authority; session capacity alone cannot authorize an order.

Morning crossings and first-extension opportunities are consumed by their defined observation. Rejection is not a standing instruction to enter later at a more convenient price. There is no automatic same-wave stop-and-re-enter policy in these four implementations.

Capacity is released by an authenticated opening-without-fill or full-position-closure settlement. An exit signal by itself does not release it. An accepted opening that is still pending therefore continues to exclude competing entries.

## 9. From signal to order and closed position

```mermaid
flowchart TD
    A[Ordered ES trade plus causal EMA/ATR receipts] --> B[ES/Daily session command actor]
    B --> C[Pure detector, wave, guard and H2 calculations]
    C --> D[Committed decision, source journal and capacity claim]
    D --> E[Opening preparation and normal workflow command]
    E --> F[Frozen DC regime and market permission]
    F --> G[Trade selection and one-leg composition]
    G --> H[Portfolio/fund risk authorization]
    H --> I[Order execution and actual emulator opening fill]
    I --> J[Persisted position monitor plus source-journal catch-up]
    J --> K[Latched exit intent and closing execution]
    K --> L[Actual closing fill, financial settlement and capacity release]
```

### 9.1 Responsibility boundaries

| Owner | Responsibility |
| --- | --- |
| Market-data/indicator actors | Produce ordered market input and valid closed-bar EMA/ATR evidence |
| `EsDailyStrategySessionCommandActor` | Own session state, detector checkpoints, wave context, source cursor, decisions and shared capacity |
| Pure calculation classes | Compute transitions and decisions without I/O, orders, service resolution or live clock reads |
| Session event projector/opening dispatch | Act only on committed decision receipts; prepare and send the existing workflow command |
| Workflow/selection/composition actors | Verify the committed decision, freeze its exact published bindings, select and construct the trade |
| Portfolio/fund authorities | Own risk approval, budget, margin/capital and permission checks |
| Order/execution actors and emulator | Accept authorized orders and produce genuine recorded fills |
| Futures position and exit actors | Own actual-fill-based trailing state, exit intent and full closure |
| Financial/capacity settlement owners | Record financial effects and release shared capacity after authoritative completion |

Rust supplies the current market-data/UI infrastructure. The implemented strategy decision rules described here are C#. Rust display contracts do not duplicate entry eligibility or risk authorization.

### 9.2 Opening evidence and construction

The opportunity contains source event-log ID, stream version, event ID, source epoch, contract/date, DC and signal ordinals/timestamps, frozen indicators, geometry, filter evidence, exact portfolio version/hash and assignment revision.

Opening preparation verifies those references, current enabled assignment, emulator account identity, account completeness/new-risk permission and flat ES capacity. It resolves the published selection activation and market-permission profile before sending `ExecuteIntrinsicTimeStrategyWorkflowCommand`.

The frozen regime permits the correct combination of EMA direction and order side. The selection catalog maps morning bullish to `LongFuture`; the other three map to `ShortFuture`. Composition produces exactly one outright futures leg, with the correct ES multiplier and signed quantity.

Quote/feed/session/event-calendar checks remain in the ordinary workflow. Publication currently configures required reference quote, feed health, session calendar and economic-event calendar authorities; it is not an unconditional trade authorization just because a strategy crossing occurred.

### 9.3 Actual fill and monitoring handoff

The monitor is anchored to the recorded authorized opening fill, not the signal price. The handoff checks the established trade, execution, one-contract quantity, $50 multiplier, fill timestamp and committed decision lineage.

Before publishing the initial position snapshot, it catches up eligible committed source frames that occurred after the signal and at/after the fill. A fill that is late, beyond valid geometry, unverified, outside authorization, or insufficiently protected can generate an immediate protection exit.

Normal full-threshold trail states are:

```text
Long:  extreme = highest post-fill price; stop = extreme − L
Short: extreme = lowest post-fill price;  stop = extreme + L
```

Morning bearish instead persists its actual opening commission and cash high-water mark.

When a source frame triggers multiple normal conditions, the calculation gives **trailing stop/drawdown precedence over target, then session flatten**. Independent invalid-source protections can latch an exit earlier. Once an exit reason is latched, replay cannot clear it merely because price improves.

The closing workflow still needs actual closing fills and settlement. Neither a target touch nor a stop calculation is itself a filled order. The source event timestamp, actor processing time and actual execution time are different facts.

## 10. Parameter-set and catalog construction

### 10.1 Root and dependency tree

```text
ES/Daily portfolio parameter set — enabled, exact account/fund/portfolio, one ES
├── MorningBull strategy version/hash
├── MorningBear strategy version/hash
├── AfternoonBullFade strategy version/hash
├── AfternoonBearExtension strategy version/hash
├── H2 failure-filter version/hash
└── Monthly morning-guard version/hash and committed history calculation

Each strategy's Workflow reference
└── Exact activation ID/version/hash and catalog deployment
    ├── Selection policy
    ├── Construction policy
    ├── Risk policy
    ├── Outright futures structure and long/short variant
    └── Composition schema/rules and exact ES product
```

The typed root enforces ES/Daily/USD, emulator-only execution and a one-contract cap. It references published children by identity, version, component code and payload hash. The current model accepts exactly the historical three distinct kinds or all four distinct kinds; an old three-policy activation cannot silently start morning bearish.

Strategy constants are validated, not freely interpreted from arbitrary form values. For example, the morning-bearish policy must retain ATR10 and drawdown2000; changing those fields requires a deliberate new supported policy rather than editing the meaning of historical v1.

The generic strategy fields `EntryFraction`, `TargetFraction` and `TrailFraction` must be read with `Kind`. Afternoon entries are extension events, not DC+25% crossings merely because a generic field contains 0.25. Morning bearish's typed cash-drawdown policy overrides the generic full-threshold trail interpretation.

### 10.2 Publication and assignment

The deployment actor coordinates execution-catalog publication, child parameter publication, guard calculation/publication, root publication, assignment and session activation. Its receipts permit an interrupted deployment to resume without rewriting already published versions.

The same logical source can retain legacy `ThreeStrategies.v1` identity strings for compatibility even when the published root references four children. That name is not the active strategy count.

The local four-strategy publication uses root version 2, assignment revision 2 and version-2 execution graphs. Version 1 remains historical. Version-2 construction admits 1–120 days to expiry, while older execution graphs retain 7–90; this supports an approaching expiry and a newly rolled quarterly contract without changing the strategy's price signal.

### 10.3 Monthly and daily changes

- Monthly: calibrate a new guard using the previous six completed calendar months; publish and assign exact new references through the deployment actor.
- Daily: activate an exact contract/date/source-lineage session; attach the committed guard and prior eligible-session history.
- At DC: freeze threshold, EMA membership and morning bullish DC features.
- Before entry: update first-15% downside when applicable, H2 current pressure, and morning-bearish signal ATR.
- After actual fill: update trailing extremes/cash peaks and latched exit state.

Historical results are not folded into a future month before their evidence exists. The H2 context is based on prior completed sessions, not knowledge of today's later outcome.

### 10.4 TODO — scheduled month-end Morning Bull calibration

**Requested; design and implementation deferred.** Add a scheduled task to prepare the following month's Morning Bull guard on the **last business day of each month, in the evening (America/New_York)**. Use the six completed calendar months ending with that month; retain the existing quantile formulas and strategy rules. This is historical calibration, not machine-learning training.

The later design must define the exact evening time, business-day/holiday calendar, and when the ending month's required sessions and source history are complete. An evening trigger must not publish a calibration from incomplete month-end evidence. Also define publication/assignment for the following month, idempotent retries or missed-run catch-up, failure notification, and how the prepared calibration is stored and reused by Development and application backtesting. Keep this work outside the strategy hot path and separate from daily H2 preparation.

This TODO does not create or enable a scheduled task, calculate a new calibration, or change any current assignment.

## 11. Risk authorization, costs and financial results

### 11.1 C# portfolio/fund authority remains mandatory

A valid signal is only an opportunity. It can be rejected by fund permissions, allocation, available settled capital, per-trade/aggregate risk, margin, account state, market health or expired evidence.

The explicitly authored execution profile uses `ES.Daily.EntryStop.v1` as its loss basis, while retaining separately disclosed stress information. For one unit:

```text
risk charge = round_up_money(
    initial trailing distance × $50
    + configured round-trip commission allowance
    + execution-allowance ticks × 0.25 × $50
    + incremental loss reserve)
```

The current publication's authoring choice is a 1% per-trade fraction, $10 round-trip commission allowance and four execution-allowance ticks. These are a risk-policy snapshot, not a claim about actual IBKR fees. The four ticks represent a $50 allowance for one ES.

Examples with zero incremental reserve:

| Initial distance | Price-risk component | With $10 fee and $50 execution allowance |
| --- | ---: | ---: |
| 12 points | $600 | $660 |
| 15 points | $750 | $810 |
| Morning bearish cash policy: 40-point equivalent | $2,000 | $2,060 |

The budget still has to support that charge; a 1% budget on $50,000 is $500 and would not admit these particular $660/$810/$2,060 examples. Publishing a policy does not raise the allocation or dollar limits. Margin and variation reserves are separate from this loss charge.

A trailing trigger and an admission allowance do not guarantee a maximum execution loss. The closing fill and fees remain authoritative.

### 11.2 P&L accounting

For one ES with order direction `d` (+1 long, −1 short):

```text
gross P&L = d × (actual closing fill − actual opening fill) × 50
net P&L   = gross P&L − actual recorded opening/closing fees and commissions
```

Slippage is already reflected in actual fill prices. Do not subtract it a second time from those same recorded fills. Research can model slippage separately when constructing simulated fills, so a research quote/trigger price must not be passed off as an application execution fill.

All worked examples in this guide are illustrative arithmetic, not newly run backtests or forecasts. The historical research used different data resolutions across periods; this document does not claim that all research years used raw ticks, or that publication proves a future annual return.

## 12. Recovery and causal correctness

The actor/event-sourcing design persists more than trade definitions. Session state includes both detector states, DC/wave context, guard/features, pressure history, input cursor, decisions and capacity. Position state includes actual fill, extreme, stop, target, last applied source receipt, latched exit and, for morning bearish, opening commission plus peak marked P&L.

Key safeguards:

- **Committed source first:** opening dispatch and monitoring consume authenticated event IDs and stream versions rather than an uncommitted UI/cache value.
- **Ordering:** ordinals must be consecutive; conflicting duplicates are rejected. Same timestamps can represent distinct ordered trades.
- **Idempotency:** stable decision/command identities and recorded operations prevent duplicate opening, closing or financial settlement on retries.
- **Restart:** actor state is restored from persisted state/events; a new process must not invent a new price path or reset a position's trailing high-water mark.
- **Handoff catch-up:** post-fill source frames are replayed into the monitor before the initial position publication.
- **Missing inputs:** live admission rejects new risk on unqualified source/indicator evidence. Recovery reinitializes the path rather than creating a DC by joining prices across a genuine unknown interval.
- **Position protection:** missing or inconsistent monitoring evidence can request a protection exit; an old queued item is not permission to ignore an existing position.
- **History:** closed historical sessions can be imported from verified local archives as capture-only evidence with provenance. They must not retrospectively open development trades.
- **No fabricated history:** missing expected receipts are distinguished from documented ineligible sessions or a genuinely small qualified context.
- **Startup ownership:** session coordination is business work after the application bootstrap/StartApplication barrier, not work performed in actor constructors.

For the two morning policies, the monitor's matching-extension test is not restricted by original wave/group ID. This matters when interpreting a trade that survives a later DC. For the afternoon policies, a later DC likewise does not itself replace their price target or exit the position.

## 13. Verification and current operational status

### 13.1 Existing coverage

The source includes independent research-reference fixtures for:

- 934 H2 pressure decisions.
- 925 morning-guard choices.
- 360 quantile cases compared with the NumPy reference.
- Threshold locking, original/symmetric detector distinctions, frozen EMA evidence, entry geometry and monitoring.
- Parameter publication, exact-version/hash binding, history receipts, capacity settlement and financial risk admission.

The 41-case automatic emulator matrix covers the four strategies, normal exits, protection/recovery scenarios and intentional H2 rejections. Its expected partition is 38 full opening/closing round trips and three deliberate no-order cases. Coverage includes actual fills, flat final positions, reserve release and idempotent settlement.

The completed 11 December qualification reported all 41 cases passing. The fresh 12 December rerun did **not** finish with a clean passing result: its saved log includes an afternoon-bearish position-protection case failing during actor shutdown because an `IServiceProvider` was already disposed. That issue and the unfinished run remain outstanding; prior results must not be substituted for a fresh complete pass.

### 13.2 What remains operationally unverified

The four parameter sets were published and assigned, including the morning-bearish typed policy. However, Development was stopped during disk cleanup. Final work still includes the shutdown issue, completing the fresh emulator suite, finishing the matching Rust UI build, restarting Development, completing fund/risk permission activation, and checking feeds/indicators and all four strategies' readiness.

Therefore this guide is **not** a claim that all four are currently running or trading-ready. Backtesting remains on hold. No paid data or live orders are required to produce this document.

Related evidence reports:

- [Morning bearish implementation and 11 December qualification](ES-Daily-MorningBear-Implementation-Verification-2026-12-11.md).
- [Four-strategy publication/activation record](ES-Daily-Four-Strategy-Activation-2026-12-12.md); its earlier pending-restart narrative is a work record, not the final runtime status.
- [Original actor-based implementation plan](ES-Daily-Three-Strategy-Actor-Implementation-Plan-v0.1.md), retaining historical three-strategy terminology.

## 14. Source map

These files are the primary authority for the implemented rules. Comments and older three-policy names should be read alongside the actual typed four-policy logic.

| Topic | Implementation |
| --- | --- |
| Scope, strategy defaults, policy IDs and parameter references | [EsDailyParameterSets.cs](../../TomasAI.IFM.Application.Contracts.Reference/ParameterSets/Models/EsDailyParameterSets.cs) |
| Publication-time restrictions on the researched constants | [EsDailyParameterModel.cs](../../TomasAI.IFM.Domain.Reference/ParameterSets/Model/EsDailyParameterModel.cs) |
| Ordered frame calculation, thresholds, wave setup and decisions | [EsDailySessionCalculation.cs](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Session/EsDailySessionCalculation.cs) |
| Original asymmetric detector and extension classification | [EsDailyOriginalAsymmetricCompute.cs](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesItiSignal/Command/Model/EsDailyOriginalAsymmetricCompute.cs) |
| Wilder ATR | [FuturesAtrWilderAccumulator.cs](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesAtrSignal/Command/Model/FuturesAtrWilderAccumulator.cs) |
| Morning guard and H2 decision rules | [EsDailyCalculations.cs](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyCalculations.cs) |
| Pressure/activity measurements | [EsDailyPriceVolume.cs](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyPriceVolume.cs) |
| Prior-session failures and guard quantiles | [EsDailyHistoryCalculations.cs](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/History/EsDailyHistoryCalculations.cs) |
| Event-sourced guard calibration | [CalculateEsDailyGuard.cs](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/History/CalculateEsDailyGuard.cs) |
| Entry geometry revalidation | [EsDailyEntryRules.cs](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyEntryRules.cs) |
| Frozen DC EMA regime | [EsDailyFrozenRegime.cs](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyFrozenRegime.cs) |
| Morning-bearish cash policy contracts | [EsDailyMorningBearPolicy.cs](../../TomasAI.IFM.Application.Contracts.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyMorningBearPolicy.cs) |
| Actual-fill monitoring and exit precedence | [EsDailyMonitoring.cs](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyMonitoring.cs) |
| Persisted position handoff and journal catch-up | [EsDailyOpeningMonitorHandoff.cs](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyOpeningMonitorHandoff.cs) |
| Committed source to workflow dispatch | [EsDailyOpeningDispatch.cs](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Session/EsDailyOpeningDispatch.cs) |
| Exact publication, account and fund opening preparation | [EsDailyOpeningPreparation.cs](../../TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailyOpeningPreparation.cs) |
| Execution-catalog construction | [EsDailyExecutionCatalog.cs](../../TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailyExecutionCatalog.cs) |
| Market permission profile | [EsDailyMarketPermission.cs](../../TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailyMarketPermission.cs) |
| Daily activation and monthly renewal | [EsDailySessionCoordinator.cs](../../TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailySessionCoordinator.cs) |
| Stop-based risk model | [EsDailyStopRiskModel.cs](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/RiskManager/Model/EsDailyStopRiskModel.cs) |
| Independent guard/H2/quantile checks | [EsDailyCalculationsTests.cs](../../TomasAI.IFM.Domain.Trade.UnitTests/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyCalculationsTests.cs) |
| Automatic lifecycle test driver | [Verify-EsDailyFourStrategies.ps1](../../scripts/Verification/Verify-EsDailyFourStrategies.ps1) |

