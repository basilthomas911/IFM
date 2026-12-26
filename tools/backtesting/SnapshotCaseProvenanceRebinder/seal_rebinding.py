"""Final seal after independent data review; existing receipts are never overwritten."""
from pathlib import Path
import json,hashlib,copy,sys
ROOT=Path(__file__).resolve().parents[3]
def load(p):return json.loads(Path(p).read_text(encoding="utf-8-sig"))
def pin(p):
 p=Path(p);return {"Path":str(p.resolve()),"Bytes":p.stat().st_size,"Sha256":hashlib.sha256(p.read_bytes()).hexdigest()}
def write(p,x):
 assert not p.exists(),p;p.write_text(json.dumps(x,indent=2),encoding="utf-8")
root=Path(sys.argv[1]).resolve();review=Path(sys.argv[2]).resolve();r=load(review)
assert r["Cases"]==16 and r["Snapshots"]==104 and r["AllowedLeafChanges"]==640 and r["EconomicsUnchanged"] and r["PreauthoredMatrixOutcomesUnchanged"] and not r["RuntimeOrEvaluatorInvoked"]
t=load(root/"technical-contract-check.json");assert t["Status"]=="Passed" and t["Cases"]==16 and t["Snapshots"]==104
diff=load(root/"exact-field-diff.json");assert len(diff["cases"])==16 and sum(len(c["changes"])for c in diff["cases"])==640
source=Path(__file__).parent;authors=[pin(p)for p in source.rglob("*")if p.is_file()and not any(q in p.parts for q in ["bin","obj","__pycache__"])]
owners=[]
for p in (source/"ContractCheck/bin/Debug/net11.0").glob("*.dll"):
 q=ROOT/".artifacts/sp11b/candidate-core-build-v4/closure"/p.name
 if q.exists():assert pin(p)["Sha256"]==pin(q)["Sha256"];owners.append(pin(p))
assert len(owners)==167
familyseals=[]
for family,old in [("matrix12",ROOT/".artifacts/sp10/matrix-cases-v1/20261219T203818428836Z"),("afbear3",ROOT/".artifacts/sp10/afbear-window-supplement-v1/20261219T210428476438Z")]:
 previous=old/"source-receipt.json";prior=load(previous)
 for f in prior["Files"]:
  p=old/Path(f["Path"]);assert pin(p)["Sha256"]==f["Sha256"] and p.stat().st_size==f["Bytes"],p
 new=root/family;receipt=copy.deepcopy(prior);receipt["Root"]=str(new);receipt["Files"]=[{"Path":str(p.relative_to(new)),"Bytes":p.stat().st_size,"Sha256":pin(p)["Sha256"]}for p in sorted(new.rglob("*"))if p.is_file()];receipt["AuthoringSources"]=authors;receipt["SelectedFrozenDllCopiesVerified"]=167
 receipt["KnownRuntimeGate"]="New immutable candidate package, independent source review, bootstrap/profile/control admission and actual integration required."
 receipt["Rebinding"]={"OriginalReceipt":pin(previous),"ExactFieldDiff":pin(root/"exact-field-diff.json"),"AuthoritativeContractCheck":pin(root/"technical-contract-check.json"),"IndependentReview":pin(review),"SharedSourceQualification":pin(ROOT/".artifacts/sp11b/shared-source-qualification-v1/SharedSourceQualification-v2.json"),"Scope":"Only compiled SHA/MVID and dependent hashes. Expected case bindings updated; all literal oracle outcomes unchanged."}
 write(new/"source-receipt.json",receipt);familyseals.append(pin(new/"source-receipt.json"))
oracle=ROOT/"tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.expected.json";assert pin(oracle)["Sha256"]=="0b461918355f78d807718617125b572ede91c9ad9be50fddfadf2e1bea21afef"
write(root/"opening/source-receipt.json",{"Schema":"IFM.SP10.CompiledProvenanceOpeningReceipt.v1","Status":"DataOnlyNotExecuted","Case":pin(root/"opening/case.json"),"LogicalHash":load(root/"opening/case.json")["contentHash"],"OriginalCase":pin(diff["cases"][0]["oldCasePath"]),"UnchangedFinancialOracle":pin(oracle),"IndependentReview":pin(review),"ExactFieldDiff":pin(root/"exact-field-diff.json")})
write(root/"source-receipt.json",{"Schema":"IFM.SP10.ImmutableCompiledProvenanceRebinding.v1","Status":"IndependentDataReviewPassed_NotRuntimeAdmission","Root":str(root),"Cases":16,"UniqueGroups":26,"Snapshots":104,"ExpectedOperatorDecisions":520,"DuplicateDeliveries":4,"ExactChangedLeaves":640,"FamilySeals":familyseals,"OpeningSeal":pin(root/"opening/source-receipt.json"),"UnchangedFinancialOracle":pin(oracle),"IndependentReview":pin(review),"AuthoritativeContractCheck":pin(root/"technical-contract-check.json"),"QualifiedOwners":owners,"AuthoringSources":authors,"OriginalCasePins":[{"Path":c["oldCasePath"],"Sha256":c["oldCaseSha256"]}for c in diff["cases"]],"StrategyEvaluations":0,"DatabaseOperations":0,"DevelopmentStarted":False,"FullLifecycleRuns":0,"FinancialGrantsInjected":False,"PriorSuccessfulResultsInjected":False,"IntegratedAcceptance":False,"Files":[pin(p)for p in sorted(root.rglob("*"))if p.is_file()]})
for p in [root/"source-receipt.json",root/"matrix12/source-receipt.json",root/"afbear3/source-receipt.json",root/"opening/source-receipt.json"]:print(pin(p))
