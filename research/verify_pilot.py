"""Independent standard-library audit of a locked research pilot. Never invokes the C# calculations.
Usage: python research/verify_pilot.py manifest.json replay-dir fit-dir evaluation-dir
The raw OHLC/stop audit below is intentionally scoped to this ordinary November-2025 EST pilot.
"""
import collections
import csv
import datetime as dt
from decimal import Decimal as D, getcontext
import hashlib
import json
import math
from pathlib import Path
import sys

getcontext().prec = 28
MINUTE = 60_000_000_000


def read(path, decimal=False):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"), parse_float=D if decimal else float)


def close(a, b, tolerance=1e-10):
    if a is None or b is None:
        assert a is None and b is None, (a, b)
    else:
        assert abs(float(a) - float(b)) <= tolerance, (a, b, tolerance)


def sigmoid(z):
    return 1 / (1 + math.exp(-z)) if z >= 0 else math.exp(z) / (1 + math.exp(z))


def loss(z, y):
    a = z if y == 0 else -z
    return max(a, 0) + math.log1p(math.exp(-abs(a)))


def transform(x, t):
    result = list(x)
    for i, column in enumerate(t["Columns"]):
        result[column] = (result[column] - t["Means"][i]) / t["Scales"][i]
    return result


def logit(x, fit):
    return fit["Intercept"] + sum(v * b for v, b in zip(x, fit["Coefficients"]))


def metrics(rows, model, dc):
    rows = [r for r in rows if r["DcAnchor"] == dc]
    counts = collections.Counter(r["Wave"] for r in rows)
    weights = [1 if dc else 1 / counts[r["Wave"]] for r in rows]
    total = sum(weights)
    if not total:
        return None, None, None, []
    brier = sum(w * (sigmoid(r["Logits"][model]) - r["Label"]) ** 2 for w, r in zip(weights, rows)) / total
    ll = sum(w * loss(r["Logits"][model], r["Label"]) for w, r in zip(weights, rows)) / total
    bins = []
    ece = 0
    for b in range(10):
        selected = [(w, r) for w, r in zip(weights, rows) if min(9, int(sigmoid(r["Logits"][model]) * 10)) == b]
        mass = sum(w for w, _ in selected)
        p = sum(w * sigmoid(r["Logits"][model]) for w, r in selected) / mass if mass else None
        y = sum(w * r["Label"] for w, r in selected) / mass if mass else None
        if mass:
            ece += mass / total * abs(p - y)
        bins.append((len(selected), mass, p, y))
    return brier, ll, ece, bins


def iso_ns(s):
    body = s.removesuffix("Z")
    main, _, fraction = body.partition(".")
    base = dt.datetime.fromisoformat(main).replace(tzinfo=dt.timezone.utc)
    return int(base.timestamp()) * 10**9 + int((fraction + "0" * 9)[:9])


def scheduled(before, after):
    # Both test sessions' warmup dates are after the Nov 2 DST transition; assert that scope explicitly.
    assert before >= iso_ns("2025-11-03T00:00:00Z")
    a = dt.datetime.fromtimestamp(before // 10**9, dt.timezone.utc) - dt.timedelta(hours=5)
    b = dt.datetime.fromtimestamp(after // 10**9, dt.timezone.utc) - dt.timedelta(hours=5)
    return a.time() == dt.time(17) and b.time() == dt.time(18) and (
        a.date() == b.date() and a.weekday() < 4 or a.weekday() == 4 and b.date() == a.date() + dt.timedelta(days=2))


def five_indicators(bars):
    results = {}; count = 0; sums = {20: D(0), 50: D(0), 200: D(0)}; emas = dict.fromkeys(sums)
    ranges = []; atr = previous = last_end = None
    for start, end, o, high, low, c in bars:
        if last_end is not None and start != last_end and not scheduled(last_end, start):
            count = 0; sums = {k: D(0) for k in sums}; emas = dict.fromkeys(sums); ranges = []; atr = previous = None
        count += 1
        for period in sums:
            if count <= period:
                sums[period] += c
                if count == period:
                    emas[period] = sums[period] / period
            else:
                emas[period] += D(2) / (period + 1) * (c - emas[period])
        tr = high - low if previous is None else max(high - low, abs(high - previous), abs(low - previous))
        if atr is None:
            ranges.append(tr)
            if len(ranges) == 14:
                atr = sum(ranges) / 14
        else:
            atr = (13 * atr + tr) / 14
        results[end] = (atr, emas[20], emas[50], emas[200]); previous = c; last_end = end
    return results


def one_indicators(bars):
    results = {}; tr = plus = minus = D(0); transitions = 0; values = []; adx = previous = None
    for start, end, o, high, low, c in bars:
        change = None; pd = md = D(0)
        if previous is not None:
            ph, pl, pc = previous
            up, down = high - ph, pl - low
            p = up if up > 0 and up > down else D(0)
            m = down if down > 0 and down > up else D(0)
            r = max(high - low, abs(high - pc), abs(low - pc)); transitions += 1
            if transitions <= 14:
                tr += r; plus += p; minus += m
            else:
                tr = tr - tr / 14 + r; plus = plus - plus / 14 + p; minus = minus - minus / 14 + m
            if transitions >= 14:
                pd = 100 * plus / tr if tr else D(0); md = 100 * minus / tr if tr else D(0)
                dx = 100 * abs(pd - md) / (pd + md) if pd + md else D(0)
                old = adx
                if len(values) < 14:
                    values.append(dx)
                    if len(values) == 14:
                        adx = sum(values) / 14
                else:
                    adx = (13 * adx + dx) / 14
                change = adx - old if old is not None else None
        results[end] = (pd, md, adx, change); previous = (high, low, c)
    return results


def audit_source(session, replay, root):
    folder = root / session["Date"]
    events = {int(e["Id"].rsplit(":", 1)[1]): e for e in replay["Events"]}
    assert len(events) == len(replay["Events"])
    buckets = {1: {}, 5: {}}; active = None; resolutions = {}; previous_ns = 0
    with (folder / "trades-all.csv").open() as f:
        for ordinal, row in enumerate(csv.DictReader(f), 1):
            ns, price = int(row["event_ns"]), D(row["price"])
            assert ns >= previous_ns; previous_ns = ns
            if ns >= session["CutoffNs"]:
                if active:
                    resolutions[active["id"]] = (0, "SessionCutoff", session["CutoffNs"], None); active = None
                continue
            for minutes, data in buckets.items():
                start = ns // (minutes * MINUTE) * (minutes * MINUTE)
                if start not in data:
                    data[start] = [start, start + minutes * MINUTE, price, price, price, price]
                b = data[start]; b[3] = max(b[3], price); b[4] = min(b[4], price); b[5] = price
            event = events.get(ordinal)
            if active:
                s = active["sign"]; active["extreme"] = max(active["extreme"], price) if s > 0 else min(active["extreme"], price)
                active["tight"] |= s * (active["extreme"] - active["p0"]) >= active["delta"] / 2
                stop = active["extreme"] - s * active["delta"] * (D(".5") if active["tight"] else 1)
                active["stop"] = max(active["stop"], stop) if s > 0 else min(active["stop"], stop)
                reason, label = None, 0
                if s * (price - active["stop"]) <= 0:
                    reason = "StopFirst"
                elif event and event["CanonicalEvent"] == 0 and event["Direction"] != s:
                    reason = "OppositeDc"
                elif event and event["CanonicalEvent"] == 3 and event["Direction"] == s:
                    assert event["Detector"]["BandLevel"] > 1
                    reason, label = "FirstExtension", 1
                if reason:
                    resolutions[active["id"]] = (label, reason, ns, f"{replay['TickHash']}:{ordinal}"); active = None
            if event and event["DcAnchor"]:
                assert active is None
                g = event["WaveGeometry"]; sign = event["Direction"]
                active = dict(id=event["WaveId"], sign=sign, p0=price, delta=g["Threshold"], extreme=price,
                              stop=price - sign * g["Threshold"], tight=False)
            if event and event["WaveGeometry"] is not None:
                assert active and active["id"] == event["WaveId"]
                g = event["WaveGeometry"]; stop = g["Stop"]
                close(active["extreme"], stop["Extreme"]); close(active["stop"], stop["Stop"])
                assert active["tight"] == stop["Tightened"]
                target = float(g["ProjectedExtension"]); d = event["Detector"]; sign = event["Direction"]
                def extension(p):
                    return sign * (p - float(d["TrendPrice"])) / float(d["Threshold"]) > 1 and (
                        p >= float(d["Extreme"]) + float(d["BandSize"]) if sign > 0 else p <= float(d["Extreme"]) - float(d["BandSize"]))
                assert extension(target)
                assert not extension(target - sign * .25) or sign * (target - sign * .25 - float(price)) <= 0
    assert ordinal == replay["SourceRows"]
    assert not active
    for w in replay["Waves"]:
        assert resolutions[w["Id"]] == (w["Label"], w["Reason"], w["TerminalNs"], w["TerminalSourceId"]), w
    warm = []
    with (folder / "warmup-bars.csv").open() as f:
        for r in csv.DictReader(f):
            warm.append([iso_ns(r["intervalstart"]), iso_ns(r["intervalend"]), *[D(r[k]) for k in ("openprice", "highprice", "lowprice", "closeprice")]])
    five = five_indicators(warm + list(buckets[5].values())); one = one_indicators(list(buckets[1].values()))
    previous_event_ns = None
    for event in replay["Events"]:
        ns = event["AtNs"]; snapshot = event["Indicators"]
        expected = five.get((ns - 10**9) // (5 * MINUTE) * (5 * MINUTE), (None,) * 4)
        for v, name in zip(expected, ("Atr", "Ema20", "Ema50", "Ema200")):
            close(v, snapshot[name], 1e-10)
        actual = one.get((ns - 10**9) // MINUTE * MINUTE)
        if actual:
            assert snapshot["Adx"] is not None
            for v, name in zip(actual, ("PlusDi", "MinusDi", "Adx", "Change")):
                close(v, snapshot["Adx"][name], 1e-10)
        expected_raw = [event["Direction"], None, None, None, None, None,
                        0 if previous_event_ns is None else math.log1p((ns-previous_event_ns)/1e9)]
        if actual and actual[2] is not None:
            expected_raw[1] = actual[2]/100
            expected_raw[2] = actual[3]/100 if actual[3] is not None else None
            expected_raw[3] = (actual[0]-actual[1])/(actual[0]+actual[1]) if actual[0]+actual[1] else 0
        if expected[0] is not None and expected[0] > 0:
            expected_raw[4] = (expected[1]-expected[2])/expected[0] if expected[1] is not None and expected[2] is not None else None
            expected_raw[5] = (expected[2]-expected[3])/expected[0] if expected[2] is not None and expected[3] is not None else None
        for i, v in enumerate(expected_raw):
            assert event["Mask"][i] == (v is not None)
            if v is not None:
                close(v,event["Raw"][i])
        context=4
        if all(v is not None for v in expected[1:]) and actual and actual[2] is not None:
            context=0 if expected[1]>expected[2]>expected[3] and actual[2]>=25 and actual[0]>actual[1] else (
                1 if expected[1]<expected[2]<expected[3] and actual[2]>=25 and actual[0]<actual[1] else 2 if actual[2]<20 else 3)
        assert context == event["Context"]
        previous_event_ns = ns
    return ordinal, len(resolutions), len(events)


def main():
    manifest_path, replay_dir, fit_dir, eval_dir = map(Path, sys.argv[1:])
    manifest = read(manifest_path); a = read(fit_dir / "model.json"); p = a["Parameters"]
    assert hashlib.sha256(manifest_path.read_bytes()).hexdigest() == a["ManifestSha256"]
    trace = read(eval_dir / "test-trace.json"); scores = read(eval_dir / "scores.json"); report = read(eval_dir / "pilot-report.json")
    alpha = None; prior_session = None; count = 0; max_error = 0; total_ll = 0
    for r in trace:
        e = r["Source"]
        if e["Session"] != prior_session:
            alpha = None; total_ll = 0; prior_session = e["Session"]; count = 0
        prior = p["Initial"] if alpha is None else [sum(alpha[i] * p["Transitions"][i][j] for i in range(3)) for j in range(3)]
        x = [(float(v) - mean) / scale if mask else None for v, mean, scale, mask in zip(e["Raw"], a["HmmMeans"], a["HmmScales"], e["Mask"])]
        logs = []
        for j in range(3):
            b = math.log(p["Events"][j][e["CanonicalEvent"]]) + math.log(p["Contexts"][j][e["Context"]])
            for d, value in enumerate(x):
                if value is not None:
                    v, mean = p["Variances"][j][d], p["Means"][j][d]
                    b += -.5 * (math.log(2 * math.pi * v) + (value - mean) ** 2 / v)
            logs.append(b)
        weighted = [math.log(pr)+b if pr else -math.inf for pr,b in zip(prior,logs)]
        peak = max(weighted); numerator = [math.exp(v-peak) for v in weighted]; mass = sum(numerator)
        alpha = [v / mass for v in numerator]; total_ll += peak + math.log(mass); count += 1
        assert count == r["ObservationCount"]
        for x0, x1 in zip(alpha, r["Alpha"]):
            max_error = max(max_error, abs(x0 - x1)); close(x0, x1)
        for x0, x1 in zip(prior, r["Prior"]): close(x0, x1)
        close(total_ll, r["SequenceLogLikelihood"], 1e-8)
        if r["RawHead"] is not None:
            g = e["Geometry"]; raw = e["Raw"]; ev = e["CanonicalEvent"]; c = e["Context"]; s = e["Direction"]
            h = [*alpha[:2], *[int(ev == k) for k in range(5)], s, g[0], g[1], g[2], g[3], g[4], raw[1], raw[2], s * raw[3], raw[4], raw[5], *[int(c == k) for k in (0, 1, 2, 4)]]
            for v, actual in zip(h, r["RawHead"]): close(v, actual)
            z = [logit(transform(h, a["HeadTransform"]), a["Head"]),
                 logit(transform(h[2:] + [raw[3], raw[6]], a["DirectTransform"]), a["Direct"]), a["RateLogit"]]
            for actual, expected in zip(r["Forecast"], z): close(actual, expected)
            for actual, expected in zip(r["Probabilities"], z): close(actual, sigmoid(expected))
    for model, panel in enumerate(report["Panels"]):
        for dc, key in ((True, "Dc"), (False, "Later")):
            brier, ll, ece, bins = metrics(scores, model, dc)
            for expected, name in zip((brier, ll, ece), ("Brier", "LogLoss", "Ece")): close(expected, panel[key][name])
            for expected, actual in zip(bins, panel[key]["Bins"]):
                assert expected[0] == actual["Forecasts"]
                for v, name in zip(expected[1:], ("Mass", "MeanProbability", "SuccessRate")): close(v, actual[name])
    training = [r for r in read(fit_dir/"training-trace.json") if r["RawHead"] is not None and r["EventualOutcome"] and r["EventualOutcome"]["Label"] in (0,1)]
    validation = [r for r in read(fit_dir/"validation-trace.json") if r["RawHead"] is not None and r["Source"]["DcAnchor"] and r["EventualOutcome"] and r["EventualOutcome"]["Label"] in (0,1)]
    fit_report = read(fit_dir/"fit-report.json")
    for direct in (False,True):
        t = a["DirectTransform" if direct else "HeadTransform"]
        def features(r):
            h=r["RawHead"]
            return h[2:]+[r["Source"]["Raw"][3],r["Source"]["Raw"][6]] if direct else h
        for i,column in enumerate(t["Columns"]):
            values=[features(r)[column] for r in training]; mean=sum(values)/len(values)
            sd=max(1e-6,math.sqrt(sum((v-mean)**2 for v in values)/len(values)))
            close(mean,t["Means"][i]);close(sd,t["Scales"][i])
        best=None
        for candidate in fit_report["DirectCandidates" if direct else "HeadCandidates"]:
            if not candidate["Converged"]:
                continue
            values=[(logit(transform(features(r),t),candidate),r["EventualOutcome"]["Label"]) for r in validation]
            br=sum((sigmoid(z)-y)**2 for z,y in values)/len(values)
            ll=sum(loss(z,y) for z,y in values)/len(values)
            if best is None or br<best[0]-1e-10 or abs(br-best[0])<=1e-10 and (ll<best[1]-1e-10 or abs(ll-best[1])<=1e-10 and candidate["Lambda"]>best[2]):
                best=(br,ll,candidate["Lambda"])
        assert best[2]==a["Direct" if direct else "Head"]["Lambda"]
    source_checks = []
    for s in manifest["Sessions"]:
        if s["Role"] == "Test":
            replay = read(replay_dir / f"{s['Date']}.json", decimal=True)
            source_checks.append(dict(session=s["Date"], counts=audit_source(s, replay, Path(manifest["InputRoot"]))))
    result = dict(status="Passed", independent="Python standard library; no C# calls", forward_events=len(trace),
                  scored_snapshots=len(scores), max_alpha_error=max_error, source_checks=source_checks,
                  checked="raw-tick OHLC EMA/ATR/ADX/context/masks; every-tick stops and terminal identities; nearest extension projection; scaled forward; training-only head transforms; independent DC-anchor lambda selection; head features/logits/probabilities; both metric panels and all calibration bins")
    (eval_dir / "independent-verification.json").write_text(json.dumps(result, indent=2))
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
