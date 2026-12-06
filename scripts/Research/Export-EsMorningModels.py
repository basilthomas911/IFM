"""Export existing fitted pipelines only; no fitting, downloads or broker access."""
import argparse,hashlib,json,pathlib
import joblib,numpy as np

def write(path,value):
    path.write_text(json.dumps(value,indent=2,allow_nan=False)+'\n',encoding='utf-8')

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source',default='.test-results/iti-bull-entry-filter-v1')
    parser.add_argument('--output',default='test-support/es-morning-strategies')
    args=parser.parse_args();source=pathlib.Path(args.source);output=pathlib.Path(args.output)
    output.mkdir(parents=True,exist_ok=True)
    folds=json.loads((source/'models/folds.json').read_text())
    rows=json.loads((source/'features/features.json').read_text())
    uid=lambda t:t['Date']+'|'+t['Wave']+'|'+str(t['SignalRow'])
    byid={uid(r['Trade']):r for r in rows}
    decisions={d['ID']:d for d in json.loads((source/'models/decisions.json').read_text()) if d['Variant']=='path_vwap_large_loss_logit'}
    artifacts=[];gold=[]
    for f in folds:
        if f['Variant']!='path_vwap_large_loss_logit':continue
        path=source/'models/fitted'/f"{f['Month']}-{f['Variant']}.joblib"
        model=joblib.load(path);imputer,scaler,classifier=model.steps[0][1],model.steps[1][1],model.steps[2][1]
        assert classifier.classes_.tolist()==[0,1]
        train=[byid[k] for k in f['TrainIDs']];test=[byid[k] for k in f['TestIDs']]
        assert max(r['Trade']['ExitNs'] for r in train)<min(r['Trade']['SignalNs'] for r in test)
        cols=f['Features'];X=np.array([[r['Features'][c] for c in cols] for r in train])
        cutoff=float(np.quantile(model.predict_proba(X)[:,1],.8))
        assert abs(cutoff-f['ProbabilityCutoff'])<1e-12
        artifact=dict(Schema='EsMorningRiskModel/v1',ModelId=f['Month']+'-path-vwap-large-loss-logit',
            ForecastMonth=f['Month'],TrainStart=f['TrainStart'],TrainEnd=f['TrainEnd'],TrainCount=len(train),
            Features=cols,Medians=imputer.statistics_.tolist(),Means=scaler.mean_.tolist(),Scales=scaler.scale_.tolist(),
            Coefficients=classifier.coef_[0].tolist(),Intercept=float(classifier.intercept_[0]),Cutoff=cutoff,
            PositiveClass='Net<=-0.5*lockedThreshold*50',TrainingRoundTripCost=27.6,
            SourceModelSha256=hashlib.sha256(path.read_bytes()).hexdigest(),TrainIds=f['TrainIDs'])
        name=f"{f['Month']}-risk-model.json";write(output/name,artifact)
        artifacts.append(dict(File=name,Sha256=hashlib.sha256((output/name).read_bytes()).hexdigest(),ModelId=artifact['ModelId']))
        for r in test:
            t=r['Trade'];d=decisions[uid(t)];values=[r['Features'][c] for c in cols]
            p=float(model.predict_proba(np.array([values]))[0,1]);assert abs(p-d['Probability'])<1e-12
            assert (p<=cutoff)==d['Accepted']
            gold.append(dict(Id=uid(t),Date=t['Date'],Artifact=name,Features=values,Probability=p,Accepted=d['Accepted'],
                SignalNs=t['SignalNs'],SignalRow=t['SignalRow'],EntryNs=t['EntryNs'],EntryRow=t['EntryRow']))
    assert len(artifacts)==6 and len(gold)==95 and sum(not g['Accepted'] for g in gold)==15
    write(output/'golden-decisions.json',gold)
    write(output/'manifest.json',dict(Schema='EsMorningFixtures/v1',ResearchOnly=True,Refitted=False,DownloadedData=False,
        Artifacts=artifacts,GoldenDecisions=95,Rejected=15,GoldenSha256=hashlib.sha256((output/'golden-decisions.json').read_bytes()).hexdigest(),
        SourceProtocolSha256=hashlib.sha256((source/'models/protocol.json').read_bytes()).hexdigest()))
    print(f'Exported {len(artifacts)} frozen pipelines and {len(gold)} reference decisions; no fitting or downloads.')

if __name__=='__main__':main()
