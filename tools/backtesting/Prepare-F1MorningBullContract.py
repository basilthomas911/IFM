"""File-only fixture pinning; no strategy evaluation, runtime capture or financial effect."""
from pathlib import Path
from decimal import Decimal
import argparse, hashlib, json

def pin(p):
    b=p.read_bytes()
    return {"path":str(p.resolve()),"bytes":len(b),"sha256":hashlib.sha256(b).hexdigest()}

def require(condition):
    if not condition:
        raise ValueError("F1 fixture identity/economics/causality validation failed")

def prepare(repo,out):
    out=out.resolve()
    if out.exists() or not out.is_relative_to(repo/".artifacts"):
        raise ValueError("Fresh candidate artifact output required")
    base=repo/".artifacts/sp12/lifecycle-fixtures/morning-bull-profit-v1"
    current=repo/".artifacts/sp12/lifecycle-fixtures/morning-bull-profit-v4"
    oracle=current/"assertions/independent-expected.json"
    original_hash="0b461918355f78d807718617125b572ede91c9ad9be50fddfadf2e1bea21afef"
    require(pin(oracle)["sha256"]==pin(base/"assertions/independent-expected.json")["sha256"]==original_hash)
    case=json.loads((current/"case.json").read_text())
    expected=json.loads(oracle.read_text())["expected"]
    funding=json.loads((current/"assertions/financial-funding-supplement.json").read_text())
    require(len(case["snapshots"])==4)
    gross=(Decimal(expected["ClosingFillPrice"])-Decimal(expected["OpeningFillPrice"]))*Decimal(expected["PointValueUsd"])*expected["OpeningQuantity"]
    net=gross-Decimal(expected["FeesUsd"])
    require(gross==400 and net==398 and funding["startingCash"]==100000)
    require(Decimal(str(funding["endingCash"]))==Decimal(funding["startingCash"])+net)
    require(funding["minimumFunding"]==50000+1000+1 and funding["actualFinancialOutputsRead"] is False)
    tape=json.loads((current/"sources/complete-future-tape.json").read_text())
    release=json.loads((current/"sources/causal-release-plan.json").read_text())
    require(len(tape["records"])==len(release["records"])==64)
    names={v["name"] for v in case["barriers"]}
    for row,step in zip(tape["records"],release["records"],strict=True):
        require(step["originalRawOrdinal"]==row["ordinal"] and step["originalRawSha256"]==row["hash"] and step["originalReceiveNs"]==row["receiveNs"])
        for k in ("requireBefore","requireAfter"):
            require(step[k] is None or step[k] in names)
    result={
      "schema":"IFM.F1.MorningBullProfitContract.v1","status":"OfflineContractPinnedRuntimeReadinessPending",
      "lifecycleExecutionAuthorized":False,
      "pins":[pin(p) for p in sorted(current.rglob("*")) if p.is_file()],
      "originalCase":pin(base/"case.json"),"originalOracle":pin(oracle),
      "exactOrderExpectation":{"contract":expected["Contract"],"openingSide":"Buy","closingSide":"Sell","quantity":expected["OpeningQuantity"],"orderType":"Limit","openingLimit":expected["OpeningLimitPrice"],"closingLimit":expected["ClosingLimitPrice"],"normalExit":expected["NormalExitReason"]},
      "economics":{"initialCash":100000,"gross":str(gross),"fees":expected["FeesUsd"],"net":str(net),"endingCash":str(Decimal(100000)+net),"minimumFunding":51001,"classification":"IndependentExpectedEconomicsNotRuntimeFillPolicy","runtimeSlippagePolicy":"RequiredExplicitRuntimeBindingPin"},
      "openingSignal":expected["OpeningSignal"],"laterExitSignal":expected["ExitSignal"],
      "clock":case["clock"],"barriers":case["barriers"],"completion":case["completion"],
      "templateMissingFinancialFields":{s["identity"]["strategyCode"]:[k for k,v in s["financialObservation"]["value"].items() if v.get("status")!="Present"] for s in case["snapshots"]},
      "unresolvedRuntimeRequirements":[
       "Capture actual account/owner/revision/grant/observed-time/authority bounds into final immutable snapshots; template is not live evidence",
       "Pin actual normal order builder, cost/fill/slippage and native-extension protection/clock/timer binding compatibility with declared oracle",
       "Genuine source/native acknowledgement and financial authority must have explicit provenance; no raw=native alias",
       "Prepared facts may precede trigger injection; no Ready/source-ACK gate during snapshot capture and no mutation after evaluation",
       "Normal shared C# workflow and protection owner must generate opening/close; expected oracle is never executable input",
       "Real financial admission/order/fill/commission/protection/close/reload receipts remain pending lifecycle assertions",
       "Current financial exposure/authority/reservations must be checked at handoff separately from snapshot",
       "Preserve original 50000-capital oracle and use explicit 100000-capital supplement; do not fit observations",
       "Standing lifecycle stop remains in force"],
      "offlineChecks":{"originalOraclePreserved":True,"fourSnapshots":True,"independentEconomics":True,"causalTapeIdentities":True,"sourceRows":64,"runtimeQualified":False}}
    out.mkdir(parents=True)
    (out/"contract.json").write_text(json.dumps(result,indent=2)+"\n")
    (out/"manifest.json").write_text(json.dumps({"schema":"IFM.F1.ContractManifest.v1","contract":pin(out/"contract.json"),"author":pin(Path(__file__))},indent=2)+"\n")
    print(json.dumps(result["offlineChecks"]))

if __name__=="__main__":
    ap=argparse.ArgumentParser();ap.add_argument("--output",type=Path,required=True)
    args=ap.parse_args();prepare(Path(__file__).resolve().parents[2],args.output)
