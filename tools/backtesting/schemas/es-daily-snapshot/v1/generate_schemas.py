from pathlib import Path
import re,json
folder=Path(__file__).resolve().parent
source=folder.parents[4]/'TomasAI.IFM.Application.Contracts.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Snapshots'
text='\n'.join((source/f).read_text(encoding='utf-8-sig') for f in ['EsDailySnapshotFacts.cs','EsDailySnapshotContracts.cs'])
def camel(s):return s[0].lower()+s[1:]
def obj(p,required=()):return {'type':'object','additionalProperties':False,'properties':p,'required':list(required)}
def splitparams(s):
 out=[];start=0;depth=0
 for i,c in enumerate(s):
  depth+=c=='<';depth-=c=='>'
  if c==',' and depth==0:out.append(s[start:i]);start=i+1
 out.append(s[start:]);return out
records={}
for m in re.finditer(r'public sealed record (\w+)(\([^;]*?\))?\s*(\{|;)',text,re.S):
 name,args,end=m.groups()
 if args:
  props={};req=[]
  for p in splitparams(args[1:-1]):
   parts=p.strip().split('=',1);typ,key=parts[0].strip().rsplit(' ',1);props[camel(key)]=typ
   if len(parts)==1 and not typ.endswith('?'):req.append(camel(key))
  records[name]=(props,req)
 elif end=='{':
  start=m.end();i=start;depth=1
  while depth:
   if text[i]=='{':depth+=1
   elif text[i]=='}':depth-=1
   i+=1
  body=text[start:i-1];props={};req=[]
  for p in re.finditer(r'public\s+(required\s+)?([\w<>?, ]+)\s+(\w+)\s*\{\s*get;\s*init;',body):
   required,typ,key=p.groups();props[camel(key)]=typ.strip()
   if required:req.append(camel(key))
  records[name]=(props,req)
defs={}
for name,items in re.findall(r'public enum (\w+)\s*\{([^}]+)\}',text):defs[name]={'type':'string','enum':[v.strip().split('=')[0].strip() for v in items.split(',')]}
def typ(t):
 t=t.strip()
 if t.endswith('?'):return {'anyOf':[typ(t[:-1]),{'type':'null'}]}
 if t=='string':return {'type':'string'}
 if t=='Guid':return {'type':'string','format':'uuid'}
 if t=='bool':return {'type':'boolean'}
 if t=='int':return {'type':'integer'}
 if t.startswith('ImmutableArray<'):return {'type':'array','items':typ(t[15:-1])}
 if t.startswith('ImmutableDictionary<'):return {'type':'object','additionalProperties':{'$ref':'#/$defs/EsDailyCanonicalValue'}}
 if t.startswith('EsDailyField<'):
  inner=t[13:-1];key='Field_'+inner
  if key not in defs:
   defs[key]={}
   props={'status':{'$ref':'#/$defs/EsDailyFieldStatus'},'value':{'anyOf':[typ(inner),{'type':'null'}]},'sourceReceipt':{'anyOf':[{'$ref':'#/$defs/EsDailySourceReceipt'},{'type':'null'}]},'reason':{'type':['string','null']},'knownThroughWatermark':{'anyOf':[{'$ref':'#/$defs/EsDailySourceReceipt'},{'type':'null'}]},'rawDiagnostic':{'type':['string','null']}}
   defs[key]=obj(props,['status'])
   defs[key]['allOf']=[{'if':{'properties':{'status':{'const':'Present'}},'required':['status']},'then':{'required':['value'],'properties':{'value':{'not':{'type':'null'}}}}},{'if':{'properties':{'status':{'const':'NotObserved'}},'required':['status']},'then':{'required':['knownThroughWatermark'],'properties':{'knownThroughWatermark':{'not':{'type':'null'}}}}}]
  return {'$ref':'#/$defs/'+key}
 return {'$ref':'#/$defs/'+t}
for name,(props,req) in records.items():defs[name]=obj({p:typ(t) for p,t in props.items()},req)
defs['EsDailyCanonicalValue']={'oneOf':[]}
for tag,value in [('Null',None),('Boolean',{'type':'boolean'}),('String',{'type':'string'}),('Integer',{'type':'string','pattern':'^-?(0|[1-9][0-9]*)$'}),('Decimal',{'type':'string','pattern':'^-?(0|[1-9][0-9]*)(\\.[0-9]+)?$'}),('Float32',{'type':'string','pattern':'^[0-9a-f]{8}$'}),('Float64',{'type':'string','pattern':'^[0-9a-f]{16}$'}),('List',{'type':'array','items':{'$ref':'#/$defs/EsDailyCanonicalValue'}}),('Map',{'type':'object','additionalProperties':{'$ref':'#/$defs/EsDailyCanonicalValue'}})]:
 props={'type':{'const':tag}};req=['type']
 if value is not None:props['bitsHex' if tag.startswith('Float') else 'value']=value;req+=['bitsHex' if tag.startswith('Float') else 'value']
 defs['EsDailyCanonicalValue']['oneOf'].append(obj(props,req))
defs['EsDailySchema']['properties']['major']={'const':1};defs['EsDailySchema']['properties']['minor']={'const':0};defs['EsDailySchema']['properties']['encodingVersion']={'const':'EsDailyCanonical.v1'}
num=defs['EsDailyNumber'];num['required']=['numericType','unit','producerVersion'];num['allOf']=[]
for kind,field,pattern in [('Int64','exactText','^-?(0|[1-9][0-9]*)$'),('Decimal','exactText','^-?(0|[1-9][0-9]*)(\\.[0-9]+)?$'),('Float32','bitsHex','^[0-9a-f]{8}$'),('Float64','bitsHex','^[0-9a-f]{16}$')]:num['allOf'].append({'if':{'properties':{'numericType':{'const':kind}},'required':['numericType']},'then':{'required':[field],'properties':{field:{'type':'string','pattern':pattern}}}})
identity=defs['EsDailyIdentity'];identity['properties']['horizon']={'const':'Daily'}
for key,prefix in [('evaluationId','esdaily.eval.v1:'),('snapshotId','esdaily.snapshot.v1:'),('groupId','esdaily.group.v1:')]:identity['properties'][key]={'type':'string','pattern':'^'+re.escape(prefix)+'[0-9a-f]{64}$'}
for key in ['namespace','evaluationScopeId','builderVersion']:identity['properties'][key]={'type':'string','minLength':1}

defs['EsDailySchema']['required']=['name','major','minor','encodingVersion']
defs['EsDailyOperatorResult']['required']=['schema','decisionId','identity','snapshotHash','operator','executionStatus','recordingIdentity','evaluatorVersion','reasonCode','explanation']
for rule in num['allOf']:
 kind=rule['if']['properties']['numericType']['const']
 rule['then']['properties']['bitsHex' if kind in ['Int64','Decimal'] else 'exactText']={'type':'null'}
# Execution/business tuples are structural. Canonical terminal slots exclude control statuses.
r=defs['EsDailyOperatorResult'];r['allOf']=[]
for stage,positive in [('RegimeDiscovery','Eligible'),('MarketCondition','Eligible'),('TradeSelection','Selected'),('OrderComposition','Composed'),('RiskManagement','RiskApproved')]:
 allowed=[positive,'NotEligible','NotApplicable','InputUnavailable','ConfigurationUnavailable']+([] if stage=='RegimeDiscovery' else ['BlockedByUpstream'])
 r['allOf'].append({'if':{'properties':{'executionStatus':{'const':'Evaluated'},'operator':{'const':stage}},'required':['executionStatus','operator']},'then':{'properties':{'businessDecision':{'enum':allowed},'recordingIdentity':{'const':'Actor'}},'required':['businessDecision','recordingIdentity']}})
for state in ['Pending','Running']:
 r['allOf'].append({'if':{'properties':{'executionStatus':{'const':state}},'required':['executionStatus']},'then':{'properties':{'businessDecision':{'type':'null'}}}})
for state in ['Failed','TimedOut','Interrupted','NotExecuted']:
 p={'businessDecision':{'const':'NoDecision'}}
 if state=='NotExecuted':p['recordingIdentity']={'const':'Controller'}
 r['allOf'].append({'if':{'properties':{'executionStatus':{'const':state}},'required':['executionStatus']},'then':{'properties':p,'required':list(p)}})


# Every version envelope names its actual payload; identity's envelope names the snapshot.
defs['EsDailyIdentity']['properties']['schema']={'allOf':[{'$ref':'#/$defs/EsDailySchema'},{'properties':{'name':{'const':'EsDailyStrategySnapshot'}}}]}
for contract in ['EvaluateEsDailyStrategySnapshotCommand','EsDailyOperatorResult','EsDailySelectionCandidateAssessment','EsDailySelectionGroupEvidence','EsDailySnapshotCase','EsDailyStrategySignalDecisionRecorded','EsDailyStrategyPipelineDecisionRecorded','EsDailyStrategyEvaluationFinalized','EsDailyStrategyEvaluationIncidentRecorded','EsDailyStrategySelectionGroupResolved']:
 schemaName={'EsDailySelectionGroupEvidence':'SelectionGroupEvidence','EsDailySelectionCandidateAssessment':'SelectionCandidateAssessment'}.get(contract,contract)
 defs[contract]['properties']['schema']={'allOf':[{'$ref':'#/$defs/EsDailySchema'},{'properties':{'name':{'const':schemaName}}}]}
 if 'schema' not in defs[contract]['required']:defs[contract]['required'].append('schema')
for key in ['decisionId','evaluatorVersion','reasonCode','explanation']:defs['EsDailyOperatorResult']['properties'][key]={'type':'string','minLength':1}
r['allOf'].append({'if':{'properties':{'businessDecision':{'const':'BlockedByUpstream'}},'required':['businessDecision']},'then':{'required':['previousResults'],'properties':{'previousResults':{'type':'array','minItems':1}}}})

names=['EsDailyStrategySnapshot','EvaluateEsDailyStrategySnapshotCommand','EsDailyOperatorResult','EsDailySelectionCandidateAssessment','EsDailySelectionGroupEvidence','EsDailyPreparationManifest','EsDailySnapshotCase','EsDailyStrategySignalDecisionRecorded','EsDailyStrategyPipelineDecisionRecorded','EsDailyStrategyEvaluationFinalized','EsDailyStrategyEvaluationIncidentRecorded','EsDailyStrategySelectionGroupResolved']
for name in names:
 schema={'$schema':'https://json-schema.org/draft/2020-12/schema','$id':'urn:ifm:es-daily-snapshot:v1:'+name,'title':name,'$ref':'#/$defs/'+name,'$defs':defs}
 (folder/(name+'.schema.json')).write_text(json.dumps(schema,indent=2)+'\n',encoding='utf-8')
(folder/'schema-catalog.json').write_text(json.dumps({'schema':'EsDailySchemaCatalog.v1','major':1,'minor':0,'encodingVersion':'EsDailyCanonical.v1','schemas':[p.name for p in sorted(folder.glob('*.schema.json'))],'compatibility':'Exact 1.0 only. Additive minor metadata needs explicit compatibility declaration and retained canonical extension data. Unknown versions are technical incompatibility; never NoTrade. Upcasts must be pure lossless transformations retaining original hash/content.'},indent=2)+'\n')
