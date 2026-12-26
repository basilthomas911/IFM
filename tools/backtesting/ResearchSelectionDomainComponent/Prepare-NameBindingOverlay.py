import pathlib,re,json,hashlib,difflib
root=pathlib.Path(__file__).resolve().parents[3]
out=root/'.artifacts/research-parity/selection-domain-overlay-v1'
out.mkdir(parents=True,exist_ok=False)
files=[
'Strategy/Workflow/IntrinsicTime/Realtime/Actor/IIntrinsicTimeStrategyWorkflowRealtimeContext.cs',
'Strategy/Workflow/IntrinsicTime/Realtime/Actor/IntrinsicTimeStrategyWorkflowRealtimeContext.cs',
'Strategy/Workflow/IntrinsicTime/Runtime/WorkflowCalculationRuntime.cs',
'Strategy/Workflow/IntrinsicTime/Runtime/WorkflowDecisionBatchRunner.cs']
records=[]
for rel in files:
 source=root/'TomasAI.IFM.Domain.Trade'/rel
 before=source.read_bytes()
 after,count=re.subn(rb'(?<![\w:.])Application\.(MarketData|Storage)\.',rb'global::TomasAI.IFM.Application.\1.',before)
 if count==0:raise RuntimeError('Expected exact failing name binding '+rel)
 target=out/'source'/rel;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(after)
 diff=''.join(difflib.unified_diff(before.decode('utf-8-sig').splitlines(True),after.decode('utf-8-sig').splitlines(True),fromfile=str(source),tofile=str(target)))
 (out/(source.stem+'.diff')).write_text(diff,encoding='utf-8')
 records.append(dict(Source=str(source),SourceSha256=hashlib.sha256(before).hexdigest(),Overlay=str(target),OverlaySha256=hashlib.sha256(after).hexdigest(),Replacements=count))
(out/'overlay-receipt.json').write_text(json.dumps(dict(Contract='ResearchDomainBuildNameBindingOverlay.v1',Purpose='Only eight failing relative namespace references; no strategy logic or original file changes',Files=records),indent=2),encoding='utf-8')
project=root/'tools/backtesting/ResearchSelectionDomainComponent/ResearchSelectionDomainComponent.csproj'
text=project.read_text(encoding='utf-8-sig')
text=text.replace('<Using Include="TomasAI.IFM.Application" Alias="Application"/>','')
exclude=';'.join('../../../TomasAI.IFM.Domain.Trade/'+f for f in files)
text=text.replace('TomasAI.IFM.Domain.Trade/bin/**/*.cs"','TomasAI.IFM.Domain.Trade/bin/**/*.cs;'+exclude+'"')
text=text.replace('</ItemGroup>','<Compile Include="../../../.artifacts/research-parity/selection-domain-overlay-v1/source/**/*.cs" Link="Overlay/%(RecursiveDir)%(Filename)%(Extension)"/></ItemGroup>')
project.write_text(text,encoding='utf-8')
print(json.dumps(dict(Files=len(records),Replacements=sum(r['Replacements'] for r in records))))
