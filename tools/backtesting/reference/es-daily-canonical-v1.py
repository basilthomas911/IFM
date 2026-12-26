"""Independent stdlib reference for EsDailyCanonical.v1 (not a strategy evaluator).

Usage: python es-daily-canonical-v1.py --verify <fixture-directory>
No application assemblies or observed workflow/financial outputs are inputs.
"""
import argparse
import hashlib
import json
import re
import struct
from pathlib import Path

VERSION = 'EsDailyCanonical.v1'

def canonical(node, depth=0):
    if depth > 64:
        raise ValueError('depth limit')
    t = node['type']
    v = node.get('value')
    def frame(tag, text):
        data = text.encode('utf-8', errors='strict')
        return tag + struct.pack('>I', len(data)) + data
    if t == 'Null': return b'N'
    if t == 'Boolean':
        if type(v) is not bool: raise ValueError('boolean required')
        return b'B' + bytes([int(v)])
    if t == 'String': return frame(b'S', v)
    if t == 'Integer':
        if not re.fullmatch(r'-?(0|[1-9][0-9]*)', v): raise ValueError('integer text')
        return frame(b'I', '0' if v == '-0' else v)
    if t == 'Decimal':
        if not re.fullmatch(r'-?(0|[1-9][0-9]*)(\.[0-9]+)?', v): raise ValueError('decimal text')
        negative = v.startswith('-')
        parts = v.lstrip('-').split('.')
        whole = parts[0].lstrip('0') or '0'
        fraction = parts[1].rstrip('0') if len(parts) == 2 else ''
        text = whole + ('.' + fraction if fraction else '')
        if negative and text != '0': text = '-' + text
        return frame(b'D', text)
    if t in ('Float32', 'Float64'):
        bits = node['bitsHex']
        if not re.fullmatch('[0-9a-f]{' + ('8' if t == 'Float32' else '16') + '}', bits):
            raise ValueError('original fixed-width lowerhex bits required')
        return (b'f' if t == 'Float32' else b'F') + bytes.fromhex(bits)
    if t == 'List':
        return b'L' + struct.pack('>I', len(v)) + b''.join(canonical(x, depth+1) for x in v)
    if t == 'Map':
        keys = sorted(v, key=lambda x: x.encode('utf-8', errors='strict'))
        return b'M' + struct.pack('>I', len(keys)) + b''.join(frame(b'S', k) + canonical(v[k], depth+1) for k in keys)
    raise ValueError('unknown structural tag')

def identity(kind, namespace, scope, trigger, strategy=None):
    names = {'eval': 'EsDailyEvaluation.v1', 'snapshot': 'EsDailySnapshot.v1', 'group': 'EsDailySelectionGroup.v1'}
    values = [names[kind], namespace, scope, trigger]
    if kind != 'group': values += [strategy, 'Daily']
    data = canonical({'type':'List','value':[{'type':'String','value':x} for x in values]})
    return 'esdaily.' + kind + '.v1:' + hashlib.sha256(data).hexdigest()

def unique(pairs):
    result = {}
    for key, value in pairs:
        if key in result: raise ValueError('duplicate JSON key: ' + key)
        result[key] = value
    return result

def project(value, exclude_hash=False):
    """WIRE-01 lossless JSON projection; numeric metadata remains in the map."""
    if value is None: return {'type':'Null'}
    if type(value) is bool: return {'type':'Boolean','value':value}
    if type(value) is int: return {'type':'Integer','value':str(value)}
    if isinstance(value,str): return {'type':'String','value':value}
    if isinstance(value,list): return {'type':'List','value':[project(x) for x in value]}
    if isinstance(value,dict):
        result={}
        for k,v in value.items():
            if exclude_hash and k=='snapshotHash': continue
            if k=='exactText' and v is not None and value.get('numericType') in ('Int64','Decimal'):
                result[k]={'type':'Integer' if value['numericType']=='Int64' else 'Decimal','value':v}
            elif k=='bitsHex' and v is not None and value.get('numericType') in ('Float32','Float64'):
                result[k]={'type':value['numericType'],'bitsHex':v}
            else: result[k]=project(v)
        return {'type':'Map','value':result}
    raise ValueError('lossy JSON number or unsupported value')

def verify(directory):
    vectors = json.loads((directory/'canonical-vectors.json').read_text(encoding='utf-8'), object_pairs_hook=unique)
    for vector in vectors['vectors']:
        data = canonical(vector['node'])
        assert data.hex() == vector['expectedHex'], vector['name']
        assert hashlib.sha256(data).hexdigest() == vector['expectedSha256'], vector['name']
    identities = json.loads((directory/'identity-vectors.json').read_text(encoding='utf-8'))
    for v in identities['vectors']:
        for kind, field in [('eval','evaluationId'),('snapshot','snapshotId'),('group','groupId')]:
            assert identity(kind,v['namespace'],v['evaluationScopeId'],v['originalTriggerId'],v['strategyCode']) == v[field]
    opening=json.loads((directory/'morning-bull-profit.opening-group.json').read_text())
    full=json.loads((directory/'opening-payload-vectors.json').read_text())
    for snapshot,vector in zip(opening['snapshots'],full['vectors'],strict=True):
        data=canonical(project(snapshot,True))
        assert data.hex()==vector['expectedHex']
        assert hashlib.sha256(data).hexdigest()==vector['expectedSha256']
        assert snapshot['snapshotHash']==vector['expectedSha256']
    scenario=json.loads((directory/'morning-bull-profit.scenario.json').read_text())
    cut=int(opening['snapshots'][0]['observationCut']['value']['knowledgeCutNs']['value']['exactText'])
    assert all(int(x['availableNs'])>cut for x in scenario['records'])
    from decimal import Decimal
    expected=json.loads((directory/'morning-bull-profit.expected.json').read_text())['expected']
    gross=(Decimal(expected['ClosingFillPrice'])-Decimal(expected['OpeningFillPrice']))*Decimal(expected['PointValueUsd'])
    assert gross==Decimal(expected['GrossPnlUsd'])
    assert gross-Decimal(expected['FeesUsd'])==Decimal(expected['NetPnlUsd'])
    assert Decimal(expected['InitialCashUsd'])+Decimal(expected['NetPnlUsd'])==Decimal(expected['FinalCashUsd'])
    boundaries=json.loads((directory/'boundary-vectors.json').read_text())['vectors']
    for vector in boundaries:
        data=canonical(vector['node'])
        assert data.hex()==vector['expectedHex']
        assert hashlib.sha256(data).hexdigest()==vector['expectedSha256']
    print(f"Verified {len(vectors['vectors'])} canonical vectors, {len(identities['vectors'])} identity sets, {len(full['vectors'])} full snapshots, {len(boundaries)} boundary inputs, temporal separation and $398 arithmetic independently.")

if __name__ == '__main__':
    parser=argparse.ArgumentParser(); parser.add_argument('--verify', type=Path, required=True)
    verify(parser.parse_args().verify)
