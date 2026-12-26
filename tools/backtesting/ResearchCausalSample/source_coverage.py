"""Select from source coverage only. No legacy trade membership or strategy execution."""
from __future__ import annotations
import argparse,csv,hashlib,importlib.util,json,pathlib,struct
from decimal import Decimal

ROOT=pathlib.Path(__file__).resolve().parents[3]
BASELINE="6818e56332cb50ac3d01716149ea3f4eb75f184f732979a8b174559f2b73fc50"
FIXTURE="ca56311c456df713ef6cfdcbcc8f9b69fbdba23039de911ab0d73e0e0daeb0fd"
def sha(data):return hashlib.sha256(data).hexdigest()
def select(plans,prepared_dates):
    candidates=[p for p in plans if p["Mode"]=="Ticks" and p["Raw"] and p["Daily"] and p["FirstDate"]==p["LastDate"] and p["FirstDate"] in prepared_dates]
    date=max(p["FirstDate"] for p in candidates)
    chosen=[p for p in candidates if p["FirstDate"]==date]
    if len(chosen)!=1:raise ValueError("Ambiguous exact source plan; no trade-based tie breaking")
    return chosen[0],len(candidates)
def match_streams(csv_stream,raw_stream):
    rows=csv.DictReader(csv_stream)
    if rows.fieldnames!=["event_ns","receive_ns","sequence","price","size","instrument","publisher","flags","action"]:raise ValueError("Exact original CSV schema required")
    count=0;equal_times=0;last=0;first=None;maximum_receive=0;size_total=0
    for r in rows:
        ns=int(r["event_ns"]);receive=int(r["receive_ns"]);sequence=int(r["sequence"]);price=Decimal(r["price"]);size=int(r["size"])
        raw=raw_stream.read(12)
        if len(raw)!=12:raise ValueError("Raw12 missing original row")
        observed_ns,quarters=struct.unpack("<qi",raw)
        if ns<last or ns<=0 or receive<=0 or sequence<0 or size<=0 or price<=0 or price*4!=int(price*4) or (ns,int(price*4))!=(observed_ns,quarters):raise ValueError("Original CSV/Raw12 exact row conflict")
        count+=1;equal_times+=int(count>1 and ns==last);last=ns;first=ns if first is None else first;maximum_receive=max(maximum_receive,receive);size_total+=size
    if raw_stream.read(1):raise ValueError("Raw12 extra original rows")
    if not count:raise ValueError("Empty source")
    return dict(OriginalRows=count,EqualTimestampRowsRetained=equal_times,FirstEventNs=first,LastEventNs=last,MaximumProviderReceiveNs=maximum_receive,TotalObservedSize=size_total,ExactAllRaw12PriceTimeTuples=True)
def main():
    parser=argparse.ArgumentParser();parser.add_argument("--output-root",type=pathlib.Path,required=True);args=parser.parse_args()
    output=args.output_root.resolve();output.mkdir(parents=True,exist_ok=False)
    spec=importlib.util.spec_from_file_location("preserved_source",ROOT/"tools/backtesting/ResearchPreservedReport/preserved_research_report.py");m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)
    archive=m.Archive(ROOT/".artifacts/sp14",BASELINE,536870912)
    history_path=ROOT/".artifacts/sp12/prepared-history-compatibility-v1/fixture.json";data=history_path.read_bytes()
    if sha(data)!=FIXTURE:raise ValueError("Original preparation identity")
    history=json.loads(data);plan,count=select(archive.metadata["coverage-register.json"]["Plans"],{x["Result"]["Summary"]["Date"] for x in history["Entries"]});date=plan["FirstDate"]
    items={"raw12":archive.reference(plan["PreparedPath"]),"trades":archive.reference(plan["TickPath"]),"warmup":archive.reference(plan["WarmupPaths"][date])}
    for item in items.values():archive.verify(item)
    if items["trades"]["Sha256"]!=plan["TickSha256"]:raise ValueError("Original source plan hash conflict")
    selected=next(x for x in history["Entries"] if x["Result"]["Summary"]["Date"]==date)
    if selected["Result"]["Provenance"]["TradesSha256"]!=items["trades"]["Sha256"] or selected["Result"]["Provenance"]["WarmupSha256"]!=items["warmup"]["Sha256"]:raise ValueError("Preserved preparation/raw lineage differs")
    original_manifest=ROOT/".artifacts/sp12/prepared-history-compatibility-v1/original-manifest.json"
    manifest_bytes=original_manifest.read_bytes()
    if sha(manifest_bytes)!=history["HistoricalManifestSha256"]:raise ValueError("Separate prepared source manifest identity")
    proof_row=next(x for x in json.loads(manifest_bytes)["Entries"] if x["Date"]==date)
    proof_path=pathlib.Path(proof_row["OriginalProofPath"]);proof_bytes=proof_path.read_bytes()
    if len(proof_bytes)>1048576 or sha(proof_bytes)!=proof_row["OriginalProofSha256"]:raise ValueError("Original separate proof supplement identity")
    (output/"original-proof-supplement.json").write_bytes(proof_bytes)
    proof_pin={"OriginalPath":str(proof_path),"Bytes":len(proof_bytes),"Sha256":sha(proof_bytes),"Supplement":"Separately pinned original prepared-history source proof; not represented as an SP14 blob"}
    with archive.verify(items["trades"]).open("r",encoding="utf-8-sig",newline="") as source,archive.verify(items["raw12"]).open("rb") as raw:observed=match_streams(source,raw)
    for item in items.values():
        path=archive.root/item["ArchiveBlob"]
        with path.open("rb") as s:
            if hashlib.file_digest(s,"sha256").hexdigest()!=item["Sha256"]:raise ValueError("Archived source changed during read")
    prior=[x for x in history["Entries"] if x["Result"]["Summary"]["Date"]<date]
    if any(x["Result"]["Summary"]["Date"]>=date for x in prior):raise ValueError("Current/future completed history leakage")
    maximum_prior=max(x["Result"]["Summary"]["CompletedThroughNs"] for x in prior)
    if maximum_prior>=observed["FirstEventNs"]:raise ValueError("Prior completed-history source extends into current source prefix")
    month=date[:7]+"-01";guard=[x for x in prior if x["Result"]["Summary"]["Date"]<month];last5=sorted(x["Result"]["Summary"]["Date"] for x in prior if x["Result"]["Summary"]["Eligible"])[-5:]
    causal={"Schema":"Research.CausalPreparedHistory.v1","AsOfSession":date,"BeforeOriginalPrefixNs":observed["FirstEventNs"],"MaximumPriorEvidenceNs":maximum_prior,"OriginalFixtureSha256":FIXTURE,"FieldsArePreparedFeaturesNotCommittedEvents":True,"Entries":prior}
    causal_bytes=json.dumps(causal,indent=2).encode();(output/"causal-history.json").write_bytes(causal_bytes)
    model={"Schema":"Research.HistoricalAvailabilityModel.v1","Id":"ProviderReceivePlusOneMillisecond","Version":"1","SourceReceive":"Original observed provider receive_ns, not an ITI generation/publication receipt","AvailableNsRule":"max(event_ns,receive_ns)+1000000","NativePublicationObserved":False,"BarPublicationRule":"completed5minute.EndNs+1000000000","ModeledStrategyTimes":"created/generated/received/captured/knowledgecut all equal modeled available_ns; provider receive remains separately observed","Scope":"ExplicitModel only; no market/financial observed parity"}
    model_bytes=json.dumps(model,indent=2).encode();(output/"availability-model.json").write_bytes(model_bytes)
    report={"Schema":"SP15.SourceCoverageSelectedSample.v1","Selection":"Latest unique Raw+Daily+Ticks plan in original prepared feature dates; no accepted-trade records read","OverlapPlans":count,"OriginalPlan":plan,"SourcePins":{k:m.pin(v) for k,v in items.items()},"OriginalProofSupplement":proof_pin,"SourceTupleObservation":observed,"OriginalFixtureSha256":FIXTURE,"CausalHistorySha256":sha(causal_bytes),"CompletedPriorSessions":len(prior),"GuardPriorMonthSessions":len(guard),"H2PriorEligibleDates":last5,"CurrentDaySummaryExcluded":True,"PriorCompletedSourcesBeforeCurrentPrefix":True,"MaximumPriorEvidenceNs":maximum_prior,"AvailabilityModelSha256":sha(model_bytes),"SavedTradesOrOutcomesRead":False,"StrategyExecuted":False,"RawCalculationsExecuted":False,"RuntimeConsumable":False,"Remaining":["Causal warmup and completed5minute indicator derivation using exact production accumulators","Actual detector-derived ITI identities across the full prefix; no saved DC/signal membership input","Four immutable source snapshots per modeled ITI, field-by-field derived/model/absent origin mapping","Explicit historical shared-configuration/calibration binding or retained missing-data decisions","Owned Research profile/package/private audit invocation and actual readback; no financial effects","Independent post-run legacy assertions/scopes; never inputs"]}
    (output/"coverage.json").write_text(json.dumps(report,indent=2)+"\n")
    print(json.dumps({"Output":str(output),"Session":date,"Plan":plan["Key"],"Rows":observed["OriginalRows"],"PriorSessions":len(prior),"GuardSessions":len(guard),"StrategyExecuted":False}))
if __name__=="__main__":main()
