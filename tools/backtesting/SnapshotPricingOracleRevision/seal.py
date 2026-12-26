"""Separate explicit oracle override; no original input or expectation is edited."""
from pathlib import Path
import json,hashlib,sys
ROOT=Path(__file__).resolve().parents[3]
def load(p):return json.loads(Path(p).read_text(encoding="utf-8-sig"))
def pin(p):
 p=Path(p);return {"Path":str(p.resolve()),"Bytes":p.stat().st_size,"Sha256":hashlib.sha256(p.read_bytes()).hexdigest()}
def save(p,x):
 assert not p.exists(),p;p.write_text(json.dumps(x,indent=2),encoding="utf-8")
new=Path(sys.argv[1]).resolve();review=Path(sys.argv[2]).resolve();assert review.is_file();old=ROOT/".artifacts/sp10/provenance-rebound-v11/20261219T225815870546Z"
d=load(new/"independent-pricing-derivation.json");assert d["CasesAudited"]==15 and d["PreparedRowsAudited"]==6 and d["ChangedPrices"]==5 and d["RationalAndDecimalAgree"] and not d["ObservedRuntimeRecordsRead"]
assert load(new/"baseline-arithmetic-parity.json")["Passed"]==12
receipts=[]
for family in ["matrix12","afbear3"]:
 source=old/family;target=new/family;before=load(source/"expected-index.json");after=load(target/"expected-index.json");inputs=load(source/"input-index.json")["cases"];overrides=[]
 for row in after["expected"]:
  prior=next(x for x in before["expected"]if x["caseAlias"]==row["caseAlias"]);model=next(x for x in inputs if x["caseAlias"]==row["caseAlias"]);case=Path(model["directory"])/"case.json";assert pin(case)["Sha256"]==row["caseSha256"]==prior["caseSha256"]==model["caseSha256"]
  previous=Path(prior["expectedPath"]);current=Path(row["expectedPath"]);assert pin(previous)["Sha256"]==prior["expectedSha256"] and pin(current)["Sha256"]==row["expectedSha256"]
  changes=[x for x in d["AllowedExpectedChanges"]if x["caseAlias"]==row["caseAlias"]];assert all(x["path"].startswith("/prepared/")and x["path"].endswith("/brokerLimit")for x in changes)
  overrides.append({"CaseAlias":row["caseAlias"],"CaseSha256":row["caseSha256"],"CasePin":pin(case),"OriginalExpectedSha256":prior["expectedSha256"],"OriginalExpected":pin(previous),"RevisedExpected":pin(current),"AllowedChanges":changes})
 receipt={"Schema":"IFM.SP10.ImmutablePricingOracleOverride.v1","Status":"IndependentlyReviewedOracleOnly_NoInputOrRuntimeChange","SourceRoot":str(source),"OracleRoot":str(target),"OriginalSourceReceipt":pin(source/"source-receipt.json"),"OriginalExpectedIndex":pin(source/"expected-index.json"),"ExpectedIndex":pin(target/"expected-index.json"),"Overrides":overrides,"IndependentDerivation":pin(new/"independent-pricing-derivation.json"),"IndependentReview":pin(review),"BaselineArithmeticParity":pin(new/"baseline-arithmetic-parity.json"),"CaseRawBytesChanged":False,"StageClaimOutcomeTuplesChanged":False,"ApplicationCodeChanged":False,"ObservedRuntimeRecordsRead":False,"RuntimeAdmissionGranted":False}
 save(target/"oracle-override.json",receipt);receipts.append(pin(target/"oracle-override.json"))
source=Path(__file__).parent;authors=[pin(p)for p in source.rglob("*")if p.is_file()and not any(q in p.parts for q in ["bin","obj","__pycache__"])]
save(new/"source-receipt.json",{"Schema":"IFM.SP10.ImmutablePricingOracleSupplement.v1","Status":"IndependentOracleRevisionOnly_NotRuntimeAdmission","OriginalCaseSource":pin(old/"source-receipt.json"),"OracleOverrides":receipts,"IndependentReview":pin(review),"AuthoringSources":authors,"InputCases":d["Cases"],"UnchangedOpeningFinancialOracle":d["UnchangedOpeningFinancialOracle"],"CasesAudited":15,"PreparedRowsAudited":6,"ChangedPrices":5,"CaseRawBytesChanged":False,"ApplicationCodeChanged":False,"ObservedRuntimeRecordsRead":False,"StageClaimOutcomeTuplesChanged":False,"StrategyEvaluations":0,"DatabaseOperations":0,"Files":[pin(p)for p in sorted(new.rglob("*"))if p.is_file()]})
for p in [new/"source-receipt.json",new/"matrix12/oracle-override.json",new/"afbear3/oracle-override.json"]:print(pin(p))
