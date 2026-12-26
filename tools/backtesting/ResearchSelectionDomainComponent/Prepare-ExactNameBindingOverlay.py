import pathlib,re,json,hashlib,difflib
root=pathlib.Path(__file__).resolve().parents[3]
out=root/'.artifacts/research-parity/selection-domain-overlay-v3'
out.mkdir(parents=True,exist_ok=False)
lines={}
for name in ['selection-domain-build-v2.log','selection-domain-build-v3.log','selection-domain-build-v4.log']:
 for path,line in re.findall(r'([^\r\n]+?\.cs)\((\d+),\d+\): error CS0234:',(root/'.artifacts/research-parity'/name).read_text(encoding='utf-8-sig')):
  source=pathlib.Path(path)
  overlay=root/'.artifacts/research-parity/selection-domain-overlay-v2/source'
  if source.is_relative_to(overlay):source=root/'TomasAI.IFM.Domain.Trade'/source.relative_to(overlay)
  lines.setdefault(source,set()).add(int(line))
records=[]
for source,selected in lines.items():
 before=source.read_bytes();parts=before.splitlines(keepends=True);changes=[]
 for number in sorted(selected):
  old=parts[number-1]
  new,count=re.subn(rb'(?<![\w:.])Application\.(MarketData|Storage|TradeBroker)\.',rb'global::TomasAI.IFM.Application.\1.',old)
  if count==0:raise RuntimeError('Expected exact failing binding '+str(source)+':'+str(number))
  parts[number-1]=new;changes.append(dict(Line=number,Count=count,Before=old.decode('utf-8').strip(),After=new.decode('utf-8').strip()))
 after=b''.join(parts);rel=source.relative_to(root/'TomasAI.IFM.Domain.Trade');target=out/'source'/rel;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(after)
 (out/(source.stem+'.diff')).write_text(''.join(difflib.unified_diff(before.decode('utf-8-sig').splitlines(True),after.decode('utf-8-sig').splitlines(True),fromfile=str(source),tofile=str(target))),encoding='utf-8')
 records.append(dict(Source=str(source),SourceSha256=hashlib.sha256(before).hexdigest(),Overlay=str(target),OverlaySha256=hashlib.sha256(after).hexdigest(),Changes=changes))
(out/'overlay-receipt.json').write_text(json.dumps(dict(Contract='ResearchDomainBuildNameBindingOverlay.v2',Purpose='Only compiler-reported relative namespace binding lines; original files unchanged',Files=records),indent=2),encoding='utf-8')
refs='../../../.artifacts/f3-adapter/child-final-v11'
exclude=';'.join('../../../TomasAI.IFM.Domain.Trade/'+str(s.relative_to(root/'TomasAI.IFM.Domain.Trade')).replace('\\','/') for s in lines)
project=root/'tools/backtesting/ResearchSelectionDomainComponent/ResearchSelectionDomainComponent.csproj'
project.write_text(f'''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework><AssemblyName>TomasAI.IFM.Domain.Trade</AssemblyName><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App"/><Using Include="TomasAI.IFM.Application.EventModelActor"/><Using Include="TomasAI.IFM.Application.EventSourcing"/><Using Include="TomasAI.IFM.Shared.OptionPricing"/><Reference Include="{refs}/*.dll" Exclude="{refs}/TomasAI.IFM.Domain.Trade.dll"/><Analyzer Include="C:/Users/basil/.nuget/packages/messagepackanalyzer/3.1.9/analyzers/roslyn4.3/cs/MessagePack.SourceGenerator.dll"/><Compile Include="../../../TomasAI.IFM.Domain.Trade/**/*.cs" Exclude="../../../TomasAI.IFM.Domain.Trade/obj/**/*.cs;../../../TomasAI.IFM.Domain.Trade/bin/**/*.cs;{exclude}" Link="Domain/%(RecursiveDir)%(Filename)%(Extension)"/><Compile Include="../../../.artifacts/research-parity/selection-domain-overlay-v3/source/**/*.cs" Link="Overlay/%(RecursiveDir)%(Filename)%(Extension)"/></ItemGroup></Project>''',encoding='utf-8')
print(json.dumps(dict(Files=len(records),Replacements=sum(c['Count'] for r in records for c in r['Changes']))))

