"""Separate oracle binding pass; never changes case inputs or executes a strategy."""
from pathlib import Path
import json,sys
from canonical_data import ROOT,sha,ref
root=Path(sys.argv[1]).resolve();index=json.loads((root/'input-index.json').read_text());design=json.loads((ROOT/'.artifacts/sp10/matrix-design-v1/scenario-input-oracle-plan.json').read_text());outputs=[]
for row in index['cases']:
 p=Path(row['directory']);coverage=json.loads((p/'coverage.json').read_text());template=next(x for x in design['cases']if x['caseAlias']==row['caseAlias']);groups=[]
 for group in coverage['groups']:
  t=next(x for x in template['expectedTemplates']if x['groupAlias']==group['alias']);groups.append({'groupId':group['groupId'],'targets':t['targets'],'resolution':t['resolution']})
 prepared=[]
 for t in template['prepared']:
  group=next(x for x in coverage['groups']if x['alias']==t['groupAlias']);prepared.append({'groupId':group['groupId'],'target':t['target'],'direction':t['direction'],'units':t['units'],'brokerLimit':float(t['brokerLimit'])})
 expected={'schema':'IFM.SP10.SnapshotMatrixExpected.v1','caseSha256':sha(p/'case.json'),'groups':groups,'prepared':prepared,'scope':'Independent authored expectations; no actual outputs read'}
 out=p/'expected.json'
 if out.exists():raise FileExistsError(out)
 out.write_text(json.dumps(expected,indent=2)+'\n');outputs.append({'caseAlias':row['caseAlias'],'caseSha256':sha(p/'case.json'),'expectedPath':str(out),'expectedSha256':sha(out),'sourceDesignSha256':sha(ROOT/'.artifacts/sp10/matrix-design-v1/scenario-input-oracle-plan.json')})
(root/'expected-index.json').write_text(json.dumps({'schema':'IFM.SP10.MatrixExpectedIndex.v1','status':'AuthoredNotExecuted','expected':outputs,'assertionsReadByInputAuthor':False,'strategyEvaluations':0},indent=2)+'\n');print(json.dumps({'ExpectedFiles':len(outputs),'UniqueGroups':sum(len(json.loads(Path(x['expectedPath']).read_text())['groups'])for x in outputs),'StrategyEvaluations':0}))
