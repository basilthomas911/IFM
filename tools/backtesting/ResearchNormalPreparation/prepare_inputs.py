"""Author provenance-explicit nonfinancial input recipes only; never imports/evaluates."""
import hashlib,json,pathlib,sys
root=pathlib.Path(__file__).resolve().parents[3]
out=root/'.artifacts/sp15/normal-preparation-inputs-v1'
out.mkdir(exist_ok=False)
def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def pin(p):
 p=p.resolve();b=p.read_bytes();return dict(Path=str(p),Bytes=len(b),Sha256=hashlib.sha256(b).hexdigest())
def save(n,x):(out/n).write_text(json.dumps(x,indent=2)+'\n',encoding='utf-8')
base=root/'.artifacts/sp12/prepared-history-compatibility-v1/component-v3'
manifest=read(base/'original-manifest.json')
subset=root/'.artifacts/sp15/nov3-original-prepared-subset-v1'
casepath=root/'.artifacts/sp12/lifecycle-fixtures/morning-bull-profit-v4/case.json'
case=read(casepath);s=case['snapshots'][0]
policy=json.loads(s['extensions']['ES.Daily.ResolvedRiskPolicy.v1']['value']['payloadJson']['value'])
signal=int(s['observationCut']['value']['signalCreatedNs']['value']['exactText'])
stop=dict(Version=1,PerTradeRiskFraction=policy['PerTradeRiskFraction'],RoundTripCommissionUsd=policy['FuturesRoundTripCommissionUsd'],ExecutionAllowanceTicks=policy['FuturesExecutionAllowanceTicks'])
native=read(root/'.artifacts/sp16/native-mapping-owned-recipe-v7/invocation.json')['Request']
def recipe(application):
 date='2026-11-04' if application else '2026-11-03'
 rows=[dict(Date=e['Date'],Contract=e['Contract'],EntryKey=e['Key']) for e in manifest['Entries'] if e['Date']<date]
 first=signal if application else 1793716200118519248
 return dict(Version=1,Scope='Application.Nov4.Original133.v1' if application else 'Research.Nov3.Causal132.v1',ValueDate=date,Contract='ES20261218',ManifestSha256=pin(base/'original-manifest.json')['Sha256'],OriginalManifest=pin(base/'original-manifest.json'),Fixture=pin(base/'fixture.json') if application else pin(subset/'fixture.json'),Binding=pin(base/'binding.json') if application else pin(subset/'binding.json'),ReadonlySourceRecipe=pin(base/'readonly-source-recipe.json'),PreparedRootQualification=pin(root/'.artifacts/sp11c/prepared-normal-root-v1/sealed-v6/qualification.json'),Rows=rows,AccountAlias='OwnedPreparationOnly',PortfolioId=101,FundId=701,StopRiskPolicy=stop,PreparationNs=((first-1_000_000_000+99)//100)*100,PreparationClockPolicy='SourceSignalCreatedMinusOneSecond.Ceil100ns.v1',InstrumentCoverage='HeldOriginalNov4.RequiresNormalImport' if application else 'Absent.HistoricalNov3',OriginalDefinition=pin(pathlib.Path(native['OriginalDefinitions']['Path'])) if application else None,PreparedDefinition=pin(pathlib.Path(native['PreparedDefinitions']['PreparedPath'])) if application else None)
for app,name in [(False,'nov3-research-recipe.json'),(True,'nov4-application-recipe.json')]:
 r=recipe(app);assert len(r['Rows'])==(133 if app else 132);assert r['ManifestSha256']=='b6062fe13d1a8df630c7e549b1a10bc62915c1f6383e5ab0198485e7919befc4';save(name,r)
save('provenance.json',dict(Schema='NormalPreparation.InputRecipes.v1',Admitted=False,ImportObserved=False,GraphObserved=False,FinancialReady=False,OriginalNumericRecalculation=0,OriginalPreparedEntriesReusedUnmodified=True,RowsSelectedBy='Original manifest Date strictly earlier than target date; no accepted trades/DC/entry/exit/PnL read',ApplicationScope='Original Nov4 fixed controlled case; 133 original cached sessions and held original Nov4 definitions; genuine normal import still required',ResearchScope='Nov3 causal132 completed prior sessions; historic Nov3 instrument metadata absent. Fresh normal publication is a permissible separately modeled comparison, not historic publication evidence',StopRiskSource=pin(casepath),StopRiskJsonPointer='/snapshots/0/extensions/ES.Daily.ResolvedRiskPolicy.v1/value/payloadJson/value',StopRiskClassification='Explicit current controlled-case policy comparison; NOT recovered legacy research policy/costs',LegacyCostDifference='Preserved research uses29.50 roundtrip/29.48 fromJuly2026; current controlled case2USD stop-policy commission must not be reported as legacy cost parity',PreparationClockClassification='Explicit simulated preparation time before first source signal; no historical publication receipt claim',RequiredActualEffects=['Root-owned PG+NATS ownership and original budget','Held399source readonly lease and original numeric loader','Normal SecuritiesDb instrument/product import from genuine held definition forNov4','132or133 real distinct import completion receipts','Normal guard/parameter/calibration/catalog/Assigned publication and actual nullable export'],RecipeFiles=[pin(out/'nov3-research-recipe.json'),pin(out/'nov4-application-recipe.json')]))
print('Authored separate Nov3 causal132 and Nov4 original133 nonfinancial recipes; no imports/evaluation/infrastructure.')
