"""Derive an explicitly synthetic same-source projection comparison, offline only.

Never launches a worker, changes a catalog, acquires data or touches a database.
All original DBN records, seed/history/definition references and trading settings
remain unchanged. Only labelled quote-only records and a 1us business-start shift
are added; the paired presets differ solely in the optional projection policy.
"""
from __future__ import annotations
import argparse
import datetime as dt
import hashlib
import json
import struct
from pathlib import Path


def sha(raw): return hashlib.sha256(raw).hexdigest()
def ref(path): return {"Path": str(path.resolve()), "Bytes": path.stat().st_size, "Sha256": sha(path.read_bytes())}
def save(path, raw):
    with path.open("xb") as stream: stream.write(raw)
def instant(text):
    value=dt.datetime.fromisoformat(text.replace("Z", "+00:00"))
    if value.utcoffset()!=dt.timedelta(0): raise ValueError("UTC input required; offsets are not normalized")
    return value
def nanos(value):
    delta=value-dt.datetime(1970,1,1,tzinfo=dt.timezone.utc)
    return (delta.days*86400+delta.seconds)*1_000_000_000+delta.microseconds*1000
def records(raw):
    if raw[:4]!=b"DBN\x03": raise ValueError("Only explicit DBN v3 controls are supported")
    start=8+struct.unpack_from("<I",raw,4)[0];position=start;rows=[]
    while position<len(raw):
        length=raw[position]*4
        if length!=368 or raw[position+1]!=10 or position+length>len(raw): raise ValueError("Expected complete MBP-10 rows")
        rows.append(raw[position:position+length]);position+=length
    return raw[:start],rows
def trade(row): return row[28]==ord("T")
def receive(row): return struct.unpack_from("<Q",row,32)[0]


def author(dataset_path, preset_path, output, count=10000, replay_executable=None, replay_executable_sha256=None):
    if output.exists(): raise FileExistsError("A new evidence directory is required")
    if type(count) is not int or not 2<=count<=10000: raise ValueError("Bounded quote prefix required")
    dataset=json.loads(dataset_path.read_bytes());preset_raw=preset_path.read_bytes();preset=json.loads(preset_raw)
    engine=None
    if (replay_executable is None)!=(replay_executable_sha256 is None):
        raise ValueError("Both candidate executable and exact SHA256 are required")
    if replay_executable is not None:
        replay_executable=Path(replay_executable)
        if not replay_executable.is_absolute() or not 0<replay_executable.stat().st_size<=64*1024*1024:
            raise ValueError("Bounded absolute replay executable required")
        engine=ref(replay_executable)
        if engine["Sha256"]!=replay_executable_sha256:
            raise ValueError("Replay executable identity differs")
    provenance_path=dataset_path.parent/"fixture-provenance-v1.json"
    provenance=json.loads(provenance_path.read_bytes())
    if provenance.get("MarketSynthetic") is not True or provenance.get("WarmupSynthetic") is not True or provenance.get("Scenario")!="morning-bull":
        raise ValueError("Requires the explicitly labelled original morning control")
    if provenance.get("Dataset")!=ref(dataset_path): raise ValueError("Original controlled dataset identity differs")
    if preset.get("QuoteProjection") is not None: raise ValueError("Original baseline must use immediate publication")
    archive,=dataset["MarketArchives"];source_path=Path(archive["Path"])
    raw=source_path.read_bytes()
    if ref(source_path)!={k:archive[k] for k in ("Path","Bytes","Sha256")}: raise ValueError("Original archive identity differs")
    header,original=records(raw);old_start=instant(dataset["BusinessStartUtc"])
    start=old_start+dt.timedelta(microseconds=1);start_ns=nanos(start)
    first=next(index for index,row in enumerate(original) if receive(row)>=start_ns)
    if not trade(original[first]) or first==0: raise ValueError("Expected first original business trade after initialization")
    before=original[first-1];after=original[first]
    # 100ns availability steps, all contained within a sub-millisecond interval.
    # Size/count updates leave the BBO prices unchanged and create no trades.
    event_start=start_ns+10000;quote_rows=[]
    if event_start+1000+(count-1)*100>=receive(after): raise ValueError("Prefix would alter original business trade chronology")
    for index in range(count):
        row=bytearray(after);event=event_start+index*100
        struct.pack_into("<Q",row,8,event);struct.pack_into("<qI",row,16,0,0)
        row[28]=ord("M");row[29]=ord("N")
        struct.pack_into("<Q",row,32,event+1000);struct.pack_into("<i",row,40,1000)
        # Repeated provider sequences are intentional controls. Original trade
        # bytes/sequences must not be rewritten to make room for invented rows.
        struct.pack_into("<I",row,44,struct.unpack_from("<I",before,44)[0])
        for level in range(10):
            struct.pack_into("<IIII",row,48+level*32+16,100+index%17,100+index%19,1+index%3,1+index%5)
        quote_rows.append(bytes(row))
    combined=original[:first]+quote_rows+original[first:]
    if any(receive(a)>receive(b) for a,b in zip(combined,combined[1:])): raise ValueError("Derived availability regressed")
    if any(trade(row) for row in quote_rows): raise ValueError("Quote-only control unexpectedly contains trades")
    if b"".join(row for row in original if trade(row))!=b"".join(row for row in combined if trade(row)):
        raise ValueError("Original trade bytes changed")
    output.mkdir(parents=True)
    market=output/"SYNTHETIC-dense-quote-prefix.mbp-10.dbn";save(market,header+b"".join(combined))
    derived=json.loads(json.dumps(dataset));derived["BusinessStartUtc"]=start.isoformat()
    derived["MarketArchives"]=[archive|ref(market)]
    if engine is not None: derived["ReplayExecutable"]=engine
    target=output/"SYNTHETIC-same-source-es-dataset-v1.json";save(target,(json.dumps(derived,indent=2)+"\n").encode())
    baseline=output/"baseline-immediate-preset-v1.json";save(baseline,preset_raw)
    policy={"PolicyVersion":"Replay.FlatRawQuoteProjection.v1","Capacity":512}
    candidate=output/"candidate-flat-projection-preset-v1.json"
    value=preset_raw.rstrip();save(candidate,value[:-1].rstrip()+b',\n  "QuoteProjection": '+json.dumps(policy,separators=(",",":")).encode()+b"\n}\n")
    effective=json.loads(candidate.read_bytes());assert effective.pop("QuoteProjection")==policy and effective==preset
    changed={"BusinessStartUtc","MarketArchives"}|({"ReplayExecutable"} if engine is not None else set())
    invariant={k:v for k,v in dataset.items() if k not in changed}
    assert invariant=={k:v for k,v in derived.items() if k not in changed}
    receipt={"Version":1,"Scope":"SyntheticControlledSameSourceProjectionComparison_NotHistoricalReturns",
        "MarketSynthetic":True,"WarmupSynthetic":True,"OriginalDataset":ref(dataset_path),"OriginalProvenance":ref(provenance_path),
        "Dataset":ref(target),"BaselinePreset":ref(baseline),"CandidatePreset":ref(candidate),"Market":ref(market),
        "OriginalRecords":len(original),"AddedQuoteOnlyRecords":count,"DerivedRecords":len(combined),
        "OriginalTradeRecords":sum(map(trade,original)),"OriginalTradeBytesSha256":sha(b"".join(row for row in original if trade(row))),
        "OriginalQuoteOnlyRecords":sum(not trade(row) for row in original),
        "DerivedQuoteOnlyRecords":sum(not trade(row) for row in combined),
        "OriginalQuoteOnlyBytesSha256":sha(b"".join(row for row in original if not trade(row))),
        "RetainedOriginalQuoteOnlyBytesSha256":sha(b"".join(row for row in combined[:first]+combined[first+count:] if not trade(row))),
        "OriginalAllRowsSubsequenceSha256":sha(b"".join(combined[:first]+combined[first+count:])),
        "OriginalAllRowsSha256":sha(b"".join(original)),"AddedQuoteBytesSha256":sha(b"".join(quote_rows)),
        "PrefixFirstReceiveNs":receive(quote_rows[0]),"PrefixLastReceiveNs":receive(quote_rows[-1]),
        "OriginalFirstBusinessTradeReceiveNs":receive(after),"PreviousOriginalReceiveNs":receive(before),
        "OldBusinessStartUtc":dataset["BusinessStartUtc"],"NewBusinessStartUtc":derived["BusinessStartUtc"],
        "UnchangedInitializationSeedsDefinitionsCalendarHistory":True,"PresetsDifferOnlyQuoteProjection":True,
        "OriginalReplayExecutable":dataset.get("ReplayExecutable"),"PairedReplayExecutable":derived.get("ReplayExecutable"),
        "NativeParityQualified":False,"FullHostParityQualified":False,"CatalogChanged":False,"Activated":False,"PaidData":False,"LiveOrders":False}
    save(output/"SYNTHETIC-comparison-provenance-v1.json",(json.dumps(receipt,indent=2)+"\n").encode())
    return receipt


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dataset",type=Path,required=True);parser.add_argument("--preset",type=Path,required=True)
    parser.add_argument("--output",type=Path,required=True);parser.add_argument("--quote-count",type=int,default=10000)
    parser.add_argument("--replay-executable",type=Path);parser.add_argument("--replay-executable-sha256")
    args=parser.parse_args();result=author(args.dataset,args.preset,args.output,args.quote_count,args.replay_executable,args.replay_executable_sha256)
    print(json.dumps({"Scope":result["Scope"],"Dataset":result["Dataset"],"Records":result["DerivedRecords"],"Activated":False}))
if __name__=="__main__":main()
