"""Read-only progress from sealed independent reviews; never from runtime counts."""
import argparse
import hashlib
import json
import math
import struct
from decimal import Decimal
from pathlib import Path


def load(path):
    return json.loads(Path(path).read_text(encoding='utf-8-sig'))


def get(obj, key):
    return next(v for k, v in obj.items() if k.lower() == key.lower())


def pin(path):
    path = Path(path)
    data = path.read_bytes()
    return dict(path=str(path.resolve()), bytes=len(data), sha256=hashlib.sha256(data).hexdigest())


def readpin(value):
    path = Path(get(value, 'path'))
    actual = pin(path)
    assert actual['bytes'] == get(value, 'bytes')
    assert actual['sha256'] == get(value, 'sha256')
    return load(path)


def validate_pair(trade, recorded):
    offer = trade['legacyOfferId']
    assert trade['mappingDisposition'] == 'ExactIdentityMapping'
    layers = {'Source', 'Opportunity', 'FillsAndCosts', 'Trade', 'Aggregate'}
    differences = [x for x in trade['differences'] if x['layer'] in layers and x['verdict'] != 'ExactMatch']
    assert {x['layer'] for x in trade['differences']} >= layers
    allowed = {(x['LegacyOfferId'], x['Field']): x for x in recorded}
    for difference in differences:
        assert difference['field'] == 'Opportunity.LockedThreshold'
        item = allowed[(offer, difference['field'])]
        assert difference['expected'] == item['Original'] and difference['actual'] == item['Current']
        a, b = float(item['Original']), float(item['Current'])
        assert math.isfinite(a) and math.isfinite(b) and a > 0 and b > 0
        bits = lambda x: int.from_bytes(struct.pack('>d', x), 'big')
        assert abs(bits(a) - bits(b)) == item['UlpDistance'] == 1
        assert item['ToleranceApplied'] is False
    return not differences


def summarize(status_path):
    status = load(status_path)
    matched = []
    excluded = []
    excluded_sessions = 0
    seen = set()
    unavailable = 0
    reviews = []
    for date, entry in status['Sessions'].items():
        review = readpin(entry['OriginalReview'])
        assert review['Date'] == date
        assert entry['CurrentExecutionVerified'] and entry['ReviewContinues']
        assert not entry['ToleranceApplied'] and not entry['ComparisonFieldsDropped']
        unavailable += review['Actual']['ExpectedSourceUnavailableRecords']
        execution = readpin(review['Execution'])
        reviews.append(entry['OriginalReview'])
        if review['LegacyComparisonCoverage']['Scope'] == 'LegacyStudyExcluded':
            assert entry['ReviewDisposition'] == 'LegacyStudyExcluded' and entry['StrictEligibleFieldParity'] is None
            assert entry['RecordedNumericDifferences'] == []
            excluded_sessions += 1
            excluded += execution['trades']
            continue
        report = readpin(review['TradeReport'])
        pairs = report['result']['trades']
        assert len(pairs) == len(execution['trades'])
        actual_numeric = {(t['legacyOfferId'], d['field']) for t in pairs for d in t['differences']
                          if d['layer'] in {'Source', 'Opportunity', 'FillsAndCosts', 'Trade', 'Aggregate'} and d['verdict'] != 'ExactMatch'}
        recorded_numeric = {(d['LegacyOfferId'], d['Field']) for d in entry['RecordedNumericDifferences']}
        assert actual_numeric == recorded_numeric
        assert len(recorded_numeric) == len(entry['RecordedNumericDifferences'])
        assert entry['StrictEligibleFieldParity'] == (not actual_numeric)
        for trade in pairs:
            offer = trade['legacyOfferId']
            assert offer not in seen
            seen.add(offer)
            matched.append(dict(Date=date, OfferId=offer, StrictFieldsExact=validate_pair(trade, entry['RecordedNumericDifferences'])))
    assert len(status['Sessions']) == status['Reviewed'] == status['VerifiedCurrent']
    counts = dict(StrictQualified=sum(e['StrictEligibleFieldParity'] is True for e in status['Sessions'].values()),
                  NumericDifferenceCases=sum(bool(e['RecordedNumericDifferences']) for e in status['Sessions'].values()),
                  StrictFailedNumericFields=sum(len(e['RecordedNumericDifferences']) for e in status['Sessions'].values()),
                  LegacyStudyExcluded=excluded_sessions)
    for key, count in counts.items():
        assert status[key] == count, 'Status summary counter conflicts with sealed per-case evidence: ' + key
    return dict(Contract='ResearchRollingVerifiedTradeProgress.v1', Reviewed=status['Reviewed'],
                StrictQualifiedSessions=counts['StrictQualified'], VerifiedCurrent=len(status['Sessions']),
                LegacyExcludedReviewed=counts['LegacyStudyExcluded'], NumericDifferenceCases=counts['NumericDifferenceCases'],
                StrictFailedNumericFields=counts['StrictFailedNumericFields'],
                OriginalTradesVerifiedEconomicDiscrete=len(matched), OriginalTradesTotal=428,
                OriginalTradesStrictAllFields=sum(x['StrictFieldsExact'] for x in matched),
                ActualExcludedTrades=len(excluded), ActualExcludedNet=str(sum((Decimal(str(x['net'])) for x in excluded), Decimal(0))),
                SourceUnavailableRecords=unavailable, Matched=matched, SessionReviews=reviews,
                StatusSnapshotSha256=hashlib.sha256(json.dumps(status, sort_keys=True).encode()).hexdigest(),
                SummarySource=pin(__file__))


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('status')
    parser.add_argument('new_output')
    args = parser.parse_args()
    result = summarize(args.status)
    output = Path(args.new_output)
    assert not output.exists(), 'Output must be fresh; preserve prior milestone proofs.'
    output.write_text(json.dumps(result, indent=2) + '\n', encoding='utf-8')
    print(json.dumps({k: v for k, v in result.items() if k not in ['Matched', 'SessionReviews', 'SummarySource']}))
