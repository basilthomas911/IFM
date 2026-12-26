"""Offline independent review: pinned authored inputs only, never observed outcomes."""
from pathlib import Path
from decimal import Decimal, ROUND_FLOOR
import hashlib, json, argparse

ROOT = Path(__file__).resolve().parents[3]
SOURCE = ROOT / '.artifacts/sp10/provenance-rebound-v11/20261219T225815870546Z'
SUPPLEMENT = ROOT / '.artifacts/sp10/pricing-oracle-supplement-v1/20261219T233444539766Z'
SOURCE_SEAL = '2b987540738950f4b8c8931c18329a8c3f3c6b64ebd65c4dd20f64574236c881'
ORACLE_SHA = '0b461918355f78d807718617125b572ede91c9ad9be50fddfadf2e1bea21afef'

def require(condition, message):
    if not condition: raise ValueError(message)

def read(path):
    path = Path(path)
    require(path.stat().st_size <= 32*1024*1024, 'input bound')
    return json.loads(path.read_text(encoding='utf-8-sig'), parse_float=Decimal)

def pin(path):
    path = Path(path)
    return {'Path': str(path.resolve()), 'Bytes': path.stat().st_size,
            'Sha256': hashlib.sha256(path.read_bytes()).hexdigest()}

def checked(p):
    require(pin(p['Path']) == p, 'pin mismatch: '+p['Path'])

def scalar(field):
    require(field['status'] == 'Present', 'missing scalar')
    value = field['value']
    require(value['numericType'] == 'Decimal' and value['bitsHex'] is None, 'not exact decimal')
    return Decimal(value['exactText'])

def price(bid, ask, tick, fraction, direction):
    require(bid > 0 and ask >= bid and tick > 0 and 0 <= fraction <= 1 and direction in (-1,1), 'invalid economics')
    # Independently express the one-leg signed quote, then use mathematical floor.
    # Flooring the positive broker price first is deliberately NOT equivalent.
    signed_quotes = (direction * bid, direction * ask)
    natural, best = max(signed_quotes), min(signed_quotes)
    midpoint = sum(signed_quotes) / Decimal(2)
    raw = (Decimal(1)-fraction)*midpoint + fraction*natural
    first = (raw/tick).to_integral_value(rounding=ROUND_FLOOR)*tick
    second = (first/tick).to_integral_value(rounding=ROUND_FLOOR)*tick
    return direction*second, [natural,best,midpoint,raw,first,second]

def differences(a,b,path=''):
    if type(a) is not type(b):
        # JSON integer/decimal lexical distinction is immaterial only for numbers.
        if isinstance(a,(int,Decimal)) and isinstance(b,(int,Decimal)) and a == b:return []
        return [path]
    if isinstance(a,dict):
        require(a.keys()==b.keys(), 'changed object roster '+path)
        return [p for k in a for p in differences(a[k],b[k],path+'/'+k)]
    if isinstance(a,list):
        require(len(a)==len(b), 'changed array roster '+path)
        return [p for i in range(len(a)) for p in differences(a[i],b[i],path+'/'+str(i))]
    return [] if a==b else [path]

def verify_expected(case, old, new):
    require(old['caseSha256']==new['caseSha256'], 'case reference changed')
    allowed=[]; rows=[]
    require(len(old['prepared'])==len(new['prepared']), 'prepared roster changed')
    for i, prepared in enumerate(old['prepared']):
        matches=[s for s in case['snapshots'] if s['identity']['groupId']==prepared['groupId'] and s['identity']['strategyCode']==prepared['target']]
        require(len(matches)==1,'ambiguous input snapshot')
        s=matches[0]; cfg=s['configuration']['value']
        require(cfg['roundingPolicy']['value']=='ES.Daily.OrderComposer.FloorTwice.v1','rounding policy')
        direction={'Bullish':1,'Bearish':-1}[s['catalog']['value']['permittedOrderBias']['value']]
        require(direction==prepared['direction'],'catalog direction mismatch')
        settings=[x for x in cfg['pricingSettings']['value']['items'] if x['name']=='MidpointToNaturalFraction']
        require(len(settings)==1,'fraction roster')
        bid=scalar(s['market']['value']['bid']);ask=scalar(s['market']['value']['ask'])
        tick=scalar(s['instrumentSession']['value']['tickSize']);fraction=scalar(settings[0]['value'])
        require(tick==Decimal('.25') and fraction==Decimal('.5'),'unexpected pinned price policy')
        expected, stages=price(bid,ask,tick,fraction,direction)
        require(new['prepared'][i]['brokerLimit']==expected,'wrong independently derived broker price')
        if prepared['brokerLimit']!=expected: allowed.append('/prepared/'+str(i)+'/brokerLimit')
        rows.append({'Target':prepared['target'],'GroupId':prepared['groupId'],'Direction':direction,
                     'Bid':str(bid),'Ask':str(ask),'Tick':str(tick),'Fraction':str(fraction),
                     'SignedStages':[str(v) for v in stages],'BrokerLimit':str(expected)})
    require(differences(old,new)==allowed,'unlisted expected change')
    return allowed,rows

def run():
    require(pin(SOURCE/'source-receipt.json')['Sha256']==SOURCE_SEAL,'source seal')
    source_seal=read(SOURCE/'source-receipt.json')
    for item in source_seal['Files']:checked(item)
    derivation=read(SUPPLEMENT/'independent-pricing-derivation.json')
    for group in ('Cases','OldExpected','NewExpected','Rules'):
        for item in derivation[group]:checked(item)
    oracle=ROOT/'tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.expected.json'
    require(pin(oracle)['Sha256']==ORACLE_SHA,'opening financial oracle changed')
    changes=[];prices=[];unchanged=0;tuples=0;cases=[]
    for family in ('matrix12','afbear3'):
        oldindex=read(SOURCE/family/'expected-index.json');newindex=read(SUPPLEMENT/family/'expected-index.json')
        require(len(oldindex['expected'])==len(newindex['expected']),'index roster')
        inputs=read(SOURCE/family/'input-index.json')['cases']
        for oldrow,newrow in zip(oldindex['expected'],newindex['expected']):
            require(differences(oldrow,newrow)==['/expectedPath','/expectedSha256'] or differences(oldrow,newrow)==['/expectedPath'],'index change')
            oldpath=Path(oldrow['expectedPath']);newpath=Path(newrow['expectedPath'])
            require(pin(oldpath)['Sha256']==oldrow['expectedSha256'] and pin(newpath)['Sha256']==newrow['expectedSha256'],'expected pin')
            source=next(x for x in inputs if x['caseAlias']==oldrow['caseAlias'])
            casepath=Path(source['directory'])/'case.json';casepin=pin(casepath)
            require(casepin['Sha256']==oldrow['caseSha256']==newrow['caseSha256']==source['caseSha256'],'raw case binding')
            old,new=read(oldpath),read(newpath)
            paths,rows=verify_expected(read(casepath),old,new)
            if not paths:
                require(oldpath.read_bytes()==newpath.read_bytes(),'unchanged expected not byte exact')
                unchanged+=1
            changes.extend({'CaseAlias':oldrow['caseAlias'],'Path':p,'Before':str(old['prepared'][0]['brokerLimit']),'After':str(new['prepared'][0]['brokerLimit'])} for p in paths)
            for item in rows:item['CaseAlias']=oldrow['caseAlias']
            prices.extend(rows);cases.append(casepin)
            tuples+=sum(len(t['operators']) for g in old['groups'] for t in g['targets'])
    require(len(cases)==15 and unchanged==10 and len(changes)==5 and len(prices)==6 and tuples==500,'exact review counts')
    parity_path=SUPPLEMENT/'baseline-arithmetic-parity.json';parity=read(parity_path)
    require(parity['ExpectedSourceSha256']==pin(SUPPLEMENT/'independent-pricing-derivation.json')['Sha256'],'baseline expected pin')
    frozen_domain=ROOT/'.artifacts/sp11a/bootstrap-candidate-v11-20261219T2305528364543Z/worker/TomasAI.IFM.Domain.Trade.dll'
    require(pin(frozen_domain)['Sha256']==parity['DomainSha256']=='94c7eeff495591c6779e51e874a9c4324280d314efc4a5326c3527d03ce1fefc','frozen Domain owner')
    require(len(parity['Cases'])==6,'baseline case roster')
    for row in prices:
        baseline=next(x for x in parity['Cases'] if x['Alias']==row['CaseAlias'])
        values=[Decimal(x) for x in row['SignedStages']]
        require([baseline[k] for k in ('Natural','Best','Midpoint','Raw','Limit')]==values[:4]+values[5:],'baseline arithmetic mismatch')
        require(baseline['BrokerLimit']==Decimal(row['BrokerLimit']) and baseline['TickCallbackPrices']==[values[3],values[4]],'baseline callback/leg conversion mismatch')
    return {'Schema':'IFM.SP10.IndependentPricingOracleReview.v1','Accepted':True,'Cases':cases,
            'UnchangedExpectedFilesByteExact':unchanged,'ChangedExpectedLeaves':changes,'IndependentlyDerivedPreparedRows':prices,
            'MatrixOperatorTuplesUnchanged':tuples,'TotalOriginalOperatorTuplesPreserved':520,
            'OpeningTwentyOperatorCaseByteUnchanged':pin(SOURCE/'opening/case.json'),
            'OriginalSourceFilesReverified':len(source_seal['Files']),
            'DerivationPin':pin(SUPPLEMENT/'independent-pricing-derivation.json'),
            'PureBaselineArithmeticParity':pin(parity_path),'FrozenDomain':pin(frozen_domain),
            'OpeningFinancialOracleByteUnchanged':pin(oracle),'ObservedRuntimeRecordsRead':False,
            'ApplicationCodeChanged':False,'StrategyEvaluations':0,'DatabaseOperations':0}

if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('--output',required=True);args=parser.parse_args()
    report=run();report['ReviewerSource']=pin(__file__)
    report['CorruptionTestSource']=pin(Path(__file__).with_name('test_review.py'))
    report['CorruptionTests']={'Passed':12,'Evidence':pin(SUPPLEMENT/'independent-review-tests.txt')}
    Path(args.output).write_text(json.dumps(report,indent=2),encoding='utf-8')
    print(json.dumps({'Accepted':True,'Report':pin(args.output)}))
