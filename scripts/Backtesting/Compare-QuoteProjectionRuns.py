"""Strict offline SAME-SOURCE synthetic full-host projection comparison.

Does not launch, reset, publish, trade or claim historical returns. Completed
product reports plus actual owned-Scylla row receipts are mandatory. A native
component benchmark or a batch count alone cannot establish full-host parity.
"""
import argparse
import hashlib
import importlib.util
import json
import re
from decimal import Decimal
from pathlib import Path


HERE=Path(__file__).resolve().parent
spec=importlib.util.spec_from_file_location("chart_comparison",HERE/"Compare-BacktestingChartRuns.py")
common=importlib.util.module_from_spec(spec);spec.loader.exec_module(common)
SCOPE="ActualPublicSyntheticControlledWorker_NotHistoricalReturns"
POLICY="Replay.FlatRawQuoteProjection.v1"


def quote_receipt(path,report,source_hash):
    value=common.read_json(path);identity=report["terminal"]
    common.require(value.get("version")==1 and value.get("scope")=="ActualOwnedScyllaRawQuoteRows_SyntheticControlled",
        "Actual owned Scylla raw quote row evidence required; native/component/batch-only evidence is insufficient")
    common.require(value.get("runid")==identity["runid"] and value.get("generation")==identity["generation"]
        and value.get("sourcemanifestsha256")==source_hash,"Stored quote evidence is foreign or stale")
    for key in ("requestsha256","targetregistrysha256"):
        expected=report["output"]["run"].get(key)
        common.require(isinstance(expected,str) and re.fullmatch(r"[0-9a-f]{64}",expected)
            and value.get(key)==expected,"Stored quote evidence request/target authority is missing or foreign")
    for field in ("scannedcompletely","stabledoubleread","matchesexpectednativerows"):
        common.require(value.get(field) is True,"Stored quote row evidence is incomplete or unverified")
    count=value.get("rawquoterowcount");expected=value.get("expectedrawquoterowcount")
    common.require(type(count) is int and 0<count<=200000 and count==expected,"Stored quote row count differs from exact native source rows")
    digest=value.get("rawquoterowssha256")
    common.require(isinstance(digest,str) and re.fullmatch(r"[0-9a-f]{64}",digest) and digest==value.get("expectedrawquoterowssha256"),
        "Actual stored raw quote digest differs from expected native source rows")
    return value


def validate_provenance(proof, source_hash):
    common.require(proof.get("scope")=="SyntheticControlledSameSourceProjectionComparison_NotHistoricalReturns"
        and proof.get("marketsynthetic") is True and proof.get("warmupsynthetic") is True
        and proof.get("dataset",{}).get("sha256")==source_hash
        and proof.get("unchangedinitializationseedsdefinitionscalendarhistory") is True,
        "Exact derived synthetic source provenance is required")
    def valid_hash(value):return isinstance(value,str) and re.fullmatch(r"[0-9a-f]{64}",value) is not None
    for original,retained in (("originalallrowssha256","originalallrowssubsequencesha256"),
                              ("originalquoteonlybytessha256","retainedoriginalquoteonlybytessha256")):
        common.require(valid_hash(proof.get(original)) and proof[original]==proof.get(retained),
            "Original trade/quote subsequence bytes are missing or changed")
    common.require(valid_hash(proof.get("originaltradebytessha256")) and valid_hash(proof.get("addedquotebytessha256")),
        "Original trades and added quote-only byte evidence required")
    counts=("originalrecords","originaltraderecords","originalquoteonlyrecords","addedquoteonlyrecords","derivedrecords","derivedquoteonlyrecords")
    common.require(all(type(proof.get(key)) is int and 0<=proof[key]<=200000 for key in counts)
        and proof["originalrecords"]>0 and 2<=proof["addedquoteonlyrecords"]<=10000
        and proof["originalrecords"]==proof["originaltraderecords"]+proof["originalquoteonlyrecords"]
        and proof["derivedrecords"]==proof["originalrecords"]+proof["addedquoteonlyrecords"]
        and proof["derivedquoteonlyrecords"]==proof["originalquoteonlyrecords"]+proof["addedquoteonlyrecords"],
        "Derived source counts omit original executable quote probes or disagree")


def require_morning_roundtrip(results, capital):
    financial=results["financial"];trades=financial["strategytrades"]
    common.require(len(trades)==1 and financial.get("establishedtrades")==financial.get("closedtrades")==1
        and financial.get("brokerfills")==2 and trades[0].get("policy")=="ES.Daily.MorningBull.GuardedEntry.v1",
        "Exactly one actual automatic Morning opening and closing trade required")
    fills=trades[0]["openingfills"]+trades[0]["closingfills"]
    common.require(len(trades[0]["openingfills"])==len(trades[0]["closingfills"])==1
        and trades[0]["openingfills"][0]["signedquantity"]==1 and trades[0]["closingfills"][0]["signedquantity"]==-1,
        "Controlled one-ES Morning fill quantities differ")
    gross=-sum(Decimal(fill["signedquantity"])*Decimal(fill["price"])*50 for fill in fills)
    fees=sum(Decimal(fill["commission"]) for fill in fills)
    common.require(gross==financial["grosspnlusd"] and fees==financial["commissionsusd"]
        and gross-fees==financial["netpnlusd"] and Decimal(capital)+gross-fees==financial["ledgercashusd"]==financial["emulatorcashusd"]
        and financial["capitalaudit"].get("capitaljournalcount")==1 and financial["capitalaudit"].get("capitalcashusd")==capital,
        "Actual accepted fills, cash, fees or single capital grant disagree")


def compare(baseline_path,candidate_path,source_path,baseline_preset_path,candidate_preset_path,
            baseline_quotes_path,candidate_quotes_path,provenance_path,contended):
    baseline,candidate=common.read_json(baseline_path),common.read_json(candidate_path)
    bi,br=common.completed(baseline,expected_scope=SCOPE);ci,cr=common.completed(candidate,expected_scope=SCOPE)
    common.require(baseline.get("evidencekind")==candidate.get("evidencekind")=="SyntheticControlled","Explicit synthetic scope required")
    common.require(common.runtime_packages(baseline)==common.runtime_packages(candidate),"Runtime packages differ")
    common.require({k:v for k,v in bi.items() if k!="strategypresetsha256"}=={k:v for k,v in ci.items() if k!="strategypresetsha256"},
        "Both variants must use the exact same source, capital, dates and execution inputs")
    source=common.verified_json(source_path,bi["sourcemanifestsha256"])
    before=common.verified_json(baseline_preset_path,bi["strategypresetsha256"])
    after=common.verified_json(candidate_preset_path,ci["strategypresetsha256"])
    common.require(baseline["output"]["effectivesettings"]==before and candidate["output"]["effectivesettings"]==after,
        "Actual effective settings differ from immutable presets")
    common.require(before.get("quoteprojection") is None,"Baseline must use immediate publication")
    mode=after.get("quoteprojection",{})
    common.require(mode.get("policyversion")==POLICY and type(mode.get("capacity")) is int and 2<=mode["capacity"]<=512
        and set(mode)=={"policyversion","capacity"},"Unknown candidate policy")
    common.require({k:v for k,v in before.items() if k!="quoteprojection"}=={k:v for k,v in after.items() if k!="quoteprojection"},
        "Presets may differ only in quote projection mode; no strategy/cost/exit retuning")
    proof=common.read_json(provenance_path)
    validate_provenance(proof,bi["sourcemanifestsha256"])
    require_morning_roundtrip(br,bi["initialcapitalusd"]);require_morning_roundtrip(cr,ci["initialcapitalusd"])
    common.require(br["chartsenabled"] is cr["chartsenabled"],"Observer mode must remain identical")
    allowed={"replay","sessionrange","financial","subscriptions","chartsenabled","chartarchive","quoteprojection","performance","historicalstrategyroundtrips"}
    common.require(set(br)<=allowed and set(cr)<=allowed,"Unknown result family requires explicit comparison review")
    for result,policy,capacity in ((br,"Immediate.v1",1),(cr,POLICY,mode["capacity"])):
        actual=result.get("quoteprojection",{})
        common.require(actual.get("policy")==policy and actual.get("capacity")==capacity and actual.get("remaining") is False
            and actual.get("nativeandinlinebrokereveryrawrecord") is True,"Actual projection mode/drain evidence is missing or inconsistent")
    selected=lambda value:{key:value[key] for key in ("replay","sessionrange","financial","subscriptions") if key in value}
    changed=common.differences(common.economic(selected(br)),common.economic(selected(cr)))
    bq=quote_receipt(baseline_quotes_path,baseline,bi["sourcemanifestsha256"])
    cq=quote_receipt(candidate_quotes_path,candidate,ci["sourcemanifestsha256"])
    common.require(bq.get("expectednativeproofsha256")==cq.get("expectednativeproofsha256")
        and isinstance(bq.get("expectednativeproofsha256"),str) and re.fullmatch(r"[0-9a-f]{64}",bq["expectednativeproofsha256"]),
        "Both actual row reads must use the same exact native expected-row proof")
    common.require(proof["derivedquoteonlyrecords"]<=bq["rawquoterowcount"]<=proof["derivedrecords"]
        and proof["derivedquoteonlyrecords"]<=cq["rawquoterowcount"]<=proof["derivedrecords"],
        "Application quote evidence omits original executable quote probes or exceeds all source records")
    if bq["rawquoterowcount"]!=cq["rawquoterowcount"] or bq["rawquoterowssha256"]!=cq["rawquoterowssha256"]:
        changed.append("$.actualScyllaRawQuoteRows")
    timing=[]
    for result in (br,cr):
        item=result.get("performance",{})
        common.require(item.get("version")==1 and item.get("phase")=="ReplayThroughCausalDrain"
            and item.get("excludesstartupandwarmup") is True and item.get("includesconcurrentobserver") is result["chartsenabled"],
            "Actual worker replay-only physical timing required; startup duration is not throughput")
        for key in ("replaywallmilliseconds","processcpumilliseconds","managedallocatedbytes","throughreconciliationandarchivewallmilliseconds"):
            common.require(isinstance(item.get(key),(int,Decimal)) and not isinstance(item[key],bool) and item[key]>=0,"Invalid physical measurement")
        common.require(item["throughreconciliationandarchivewallmilliseconds"]>=item["replaywallmilliseconds"],"Invalid timing chronology")
        timing.append(item)
    return {"Version":1,"Scope":"OfflineSameSourceSyntheticControlledFullHostComparison_NotHistoricalReturns",
        "EconomicAndSourceParity":not changed,"Differences":changed,"Contended":bool(contended),
        "PhysicalTimingQualification":"Contended diagnostic only" if contended else "One measured matched pair; repeat alternating trials before estimating improvement",
        "BaselinePerformance":timing[0],"CandidatePerformance":timing[1],"VerifiedEngineSha256":common.engines(source),
        "SourceRecords":proof["derivedrecords"],"SourceQuoteOnlyRecords":proof["derivedquoteonlyrecords"],
        "RawQuoteCountBasis":"Actual native-published rows after initialization cutoff; private warmup rows are excluded.",
        "RawQuoteRows":bq["rawquoterowcount"],"RawQuoteRowsSha256":bq["rawquoterowssha256"],
        "Segments":[bq.get("segmentcount"),cq.get("segmentcount")],
        "EvidenceSha256":[hashlib.sha256(Path(path).read_bytes()).hexdigest() for path in
            (baseline_path,candidate_path,baseline_quotes_path,candidate_quotes_path,provenance_path)],
        "Limitations":["Synthetic execution mechanics only; no historical profitability or strategy edge is implied.",
            "Only reviewed run-specific IDs are alpha-renamed; prices, quantities, fees, timestamps, NAV, reserves and unknown economic fields remain exact.",
            "Raw quote evidence is flattened row-by-row; grouping and per-segment random IDs are not source data.",
            "Opaque run-specific ledger/history hashes remain provenance; they are not economic equivalence checksums."]}


def main():
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("baseline","candidate","source","baseline-preset","candidate-preset","baseline-quotes","candidate-quotes","provenance","output"):
        p.add_argument("--"+name,type=Path,required=True)
    p.add_argument("--contended",choices=("yes","no"),required=True);a=p.parse_args()
    value=compare(a.baseline,a.candidate,a.source,a.baseline_preset,a.candidate_preset,a.baseline_quotes,a.candidate_quotes,a.provenance,a.contended=="yes")
    with a.output.open("x",encoding="utf8") as stream:json.dump(value,stream,indent=2,default=lambda item:str(item) if isinstance(item,Decimal) else item)
    return 0 if value["EconomicAndSourceParity"] else 1
if __name__=="__main__":raise SystemExit(main())
