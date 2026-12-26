"""Data-only synthetic policy author. No oracle, detector, workflow or process is an input."""
from pathlib import Path
import argparse, hashlib, json, math, struct

def pin(path):
    value=path.read_bytes()
    return {"Path":str(path),"Length":len(value),"Sha256":hashlib.sha256(value).hexdigest()}

def author(opening, original, output, repo):
    opening,original,output=opening.resolve(),original.resolve(),output.resolve()
    if output.exists() or not output.is_relative_to((repo/".artifacts/sp12").resolve()):
        raise ValueError("Fresh owned SP12 output required")
    value=json.loads(opening.read_text(encoding="utf-8-sig"))
    matches=[(i,s) for i,s in enumerate(value["snapshots"]) if s["identity"]["strategyCode"]=="MorningBull"]
    if len(matches)!=1: raise ValueError("Exactly one original Morning Bull snapshot required")
    index,snapshot=matches[0]
    source=[]
    for pointer,item in [(f"/snapshots/{index}/dcIndicators/value/atr14",snapshot["dcIndicators"]["value"]["atr14"]),
                         (f"/snapshots/{index}/market/value/currentIndicators/value/atr14",snapshot["market"]["value"]["currentIndicators"]["value"]["atr14"])]:
        number=item.get("value")
        if item.get("status")!="Present" or not number or number["numericType"]!="Float64" or number["unit"]!="points":
            raise ValueError("Explicit supplied Float64 ATR14 observation required")
        bits=number["bitsHex"];atr=struct.unpack(">d",bytes.fromhex(bits))[0]
        if not math.isfinite(atr) or atr<=0: raise ValueError("Positive finite supplied ATR14 required")
        source.append({"JsonPointer":pointer,"ExactBitsHex":bits,"Value":atr,"ProducerVersion":number["producerVersion"]})
    if source[0]["ExactBitsHex"]!=source[1]["ExactBitsHex"]: raise ValueError("Supplied ATR observations disagree; no implicit choice or averaging")
    data=original.read_bytes()
    if len(data)>1048576 or data[:4]!=b"DBN\x03" or 8+struct.unpack_from("<I",data,4)[0]!=128: raise ValueError("Bounded complete original DBNv3 required")
    roster=[];rows=[];at=128
    while at<len(data):
        size=data[at]*4
        if size!=368 or at+size>len(data) or data[at+1]!=10 or len(roster)>=4096: raise ValueError("Complete bounded original MBP10 roster required")
        raw=data[at:at+size];ordinal=len(roster)+1;action=chr(raw[28])
        roster.append({"originalRawOrdinal":ordinal,"action":action,"eventNs":struct.unpack_from("<q",raw,8)[0],"receiveNs":struct.unpack_from("<q",raw,32)[0],"originalProviderSequence":struct.unpack_from("<I",raw,44)[0],"originalRecordSha256":hashlib.sha256(raw).hexdigest()})
        if action=="T": rows.append({"rawOrdinal":ordinal,"atr14":source[0]["Value"]})
        at+=size
    if not rows: raise ValueError("Original trade rows required")
    instrument=snapshot["instrumentSession"]["value"];contract=instrument["contract"]["value"];date=instrument["valueDate"]["value"]
    output.mkdir(parents=True)
    def write(name,body): (output/name).write_text(json.dumps(body,indent=2,allow_nan=False)+"\n",encoding="utf-8")
    write("calibration.json",{"schema":"ES.Daily.NativeFactCalibrationInput.v1","classification":"SyntheticControlled","contract":contract,"valueDate":date,"originalSourceSha256":hashlib.sha256(data).hexdigest(),"rows":rows})
    write("raw-roster.json",{"schema":"ES.Daily.OriginalRawCalibrationRoster.v1","originalSource":pin(original),"records":roster,"calibrationTradeRows":len(rows),"rawOrdinalIsNativeOrdinal":False,"rawOrdinalIsAckSequence":False})
    write("provenance.json",{"schema":"ES.Daily.SyntheticCalibrationAuthoring.v1","policy":"SyntheticControlled.HoldOriginalOpeningAtr14.v1","scope":"All trade rows in the complete declared original source, including prefix and future continuation","classification":"SyntheticControlled","originalOpening":pin(opening),"originalSnapshotHash":snapshot.get("snapshotHash"),"numericSources":source,"originalSource":pin(original),"calibration":pin(output/"calibration.json"),"roster":pin(output/"raw-roster.json"),"historicalAtrTrajectoryRecovered":False,"inferredFromLockedThreshold":False,"expectedOracleRead":False,"calibrationChosenFromTradeOutcomes":False,"workflowInvoked":False,"nativeProcessInvoked":False,"financialLifecycleInvoked":False,"originalFixturesModified":False})
    return output

if __name__=="__main__":
    parser=argparse.ArgumentParser();parser.add_argument("opening",type=Path);parser.add_argument("original",type=Path);parser.add_argument("output",type=Path);args=parser.parse_args()
    root=Path(__file__).resolve().parents[2]
    print(author(args.opening,args.original,args.output,root))
