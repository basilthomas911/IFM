"""Independent literal window/one-shot oracle; does not alter input files."""
from pathlib import Path
import json,sys
from canonical_data import sha
root=Path(sys.argv[1]).resolve();index=json.loads((root/'input-index.json').read_text());focus='AfternoonBearExtension';targets=['MorningBull','MorningBear','AfternoonBullFade',focus];ops=['RegimeDiscovery','MarketCondition','TradeSelection','OrderComposition','RiskManagement']
blocked=('BlockedByUpstream','PIPELINE.UPSTREAM_BLOCKED');tsblocked=('BlockedByUpstream','TS.BLOCKED_BY_UPSTREAM')
def tuples(values):return[dict(operator=o,executionStatus='Evaluated',decision=d,reasonCode=r)for o,(d,r)in zip(ops,values,strict=True)]
outside=tuples([('NotApplicable','RD.OUTSIDE_ENTRY_WINDOW'),blocked,tsblocked,blocked,blocked]);wrong_direction=tuples([('NotEligible','RD.WAVE_DIRECTION'),blocked,tsblocked,blocked,blocked]);positive=tuples([('Eligible','RD.ELIGIBLE'),('Eligible','MC.AVAILABLE'),('Selected','ES_DAILY.SOLE_CANDIDATE'),('Composed','OC.COMPOSED'),('RiskApproved','RM.PURE_RISK_APPROVED')]);missed=tuples([('Eligible','RD.ELIGIBLE'),('Eligible','MC.AVAILABLE'),('NotEligible','TS.MISSED_FIRST_EVENT'),blocked,blocked]);outputs=[]
for row in index['cases']:
 directory=Path(row['directory']);coverage=json.loads((directory/'coverage.json').read_text());mode=directory.name;groups=[];prepared=[]
 for position,g in enumerate(coverage['groups']):
  selected=mode=='SecondWindowPositive'or mode=='CrossWindowConsumed'and position==0;before=int(g['signalNs'])<1793822400000000000
  ts=[{'target':t,'operators':positive if selected else missed}if t==focus else{'target':t,'operators':wrong_direction if t=='AfternoonBullFade'and before else outside}for t in targets]
  disposition='Consumed'if selected else'AlreadyConsumed'if mode=='CrossWindowConsumed'else'Closed'if position==0 else'AlreadyClosed'
  resolution={'outcomeCode':'ES_DAILY.SOLE_CANDIDATE'if selected else'ES_DAILY.NO_CANDIDATE','eligible':[focus]if selected else[],'unknown':[],'finalSelected':[focus]if selected else[],'consumption':[{'target':focus,'disposition':disposition,'opportunityAlias':'DC1.AfternoonBearExtension'}]};groups.append({'groupId':g['groupId'],'targets':ts,'resolution':resolution})
  if selected:prepared.append({'groupId':g['groupId'],'target':focus,'direction':-1,'units':1,'brokerLimit':5984.75})
 expected={'schema':'IFM.SP10.SnapshotMatrixExpected.v1','caseSha256':sha(directory/'case.json'),'groups':groups,'prepared':prepared,'scope':'Independent authored AF Bear second-window/cross-window expectations; no actual outputs read'};output=directory/'expected.json'
 if output.exists():raise FileExistsError(output)
 output.write_text(json.dumps(expected,indent=2)+'\n');outputs.append({'caseAlias':row['caseAlias'],'caseSha256':sha(directory/'case.json'),'expectedPath':str(output),'expectedSha256':sha(output)})
(root/'expected-index.json').write_text(json.dumps({'schema':'IFM.SP10.MatrixExpectedIndex.v1','status':'AuthoredNotExecuted','expected':outputs,'assertionsReadByInputAuthor':False,'strategyEvaluations':0},indent=2)+'\n');print(json.dumps({'Cases':len(outputs),'UniqueGroups':5,'ExpectedOperatorTuples':100,'StrategyEvaluations':0}))
