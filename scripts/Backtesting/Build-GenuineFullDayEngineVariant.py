"""Prepare the predeclared genuine November 4 full session; no activation or lifecycle."""
import argparse
import copy
import hashlib
import json
from pathlib import Path

ORIGINAL_SHA256 = "fc26830c3783ac4752f9b5b09e00c95e11ad2a53bbc09f2a5ad192c204ecfc4e"
SCOPE = "GenuineFullDayEngineOnlyDerivative_NotTradingAcceptance"


def reference(path):
    path=Path(path);raw=path.read_bytes()
    return {"Path":str(path.resolve()),"Bytes":len(raw),"Sha256":hashlib.sha256(raw).hexdigest()}


def build(source, executable, expected_engine_sha256, preset, output):
    source,executable,preset,output=map(Path,(source,executable,preset,output))
    if output.exists(): raise FileExistsError("A new review directory is required")
    original=reference(source)
    if original['Sha256']!=ORIGINAL_SHA256: raise ValueError("Exact predeclared original full-day source required")
    if not executable.is_absolute() or not 0<executable.stat().st_size<=64*1024*1024:
        raise ValueError("Bounded absolute executable required")
    engine=reference(executable)
    if engine['Sha256']!=expected_engine_sha256: raise ValueError("Executable hash differs")
    document=json.loads(source.read_bytes());settings=json.loads(preset.read_bytes())
    if document['ValueDate']!='2026-11-04' or settings.get('QuoteProjection') is not None:
        raise ValueError("Predeclared full day with immediate projection required")
    derived=copy.deepcopy(document);derived['ReplayExecutable']=engine
    if {k:v for k,v in derived.items() if k!='ReplayExecutable'}!={k:v for k,v in document.items() if k!='ReplayExecutable'}:
        raise ValueError("Only executable identity may change")
    output.mkdir(parents=True)
    target=output/'GENUINE-full-Nov4-range-engine-source.json'
    target.write_text(json.dumps(derived,indent=2)+'\n',encoding='utf8')
    proof={"Version":1,"Scope":SCOPE,"PredeclaredValueDate":"2026-11-04",
        "OriginalDataset":original,"DerivedDataset":reference(target),"OriginalReplayExecutable":document['ReplayExecutable'],
        "PairedReplayExecutable":engine,"StrategyPreset":reference(preset),"OnlyDatasetFieldChanged":"ReplayExecutable",
        "InitialHistoryStartUtc":document['InitialHistoryStartUtc'],"InitializationPublicationStartUtc":document['InitializationPublicationStartUtc'],
        "BusinessStartUtc":document['BusinessStartUtc'],"BusinessExclusiveEndUtc":document['BusinessExclusiveEndUtc'],
        "AllOriginalSourceReferencesPreserved":True,"OvernightBusinessInputsPreserved":True,"QuoteProjectionEnabled":False,
        "SourceReferencesRehashed":False,"TradingAcceptanceQualified":False,"Activated":False,"PaidData":False,"LiveOrders":False}
    (output/'GENUINE-full-day-engine-provenance.json').write_text(json.dumps(proof,indent=2)+'\n',encoding='utf8')
    fragment=[{"Choice":{"Name":"GENUINE FULL DAY - November 4 - range-aware decoder - research comparison pending",
        "SourceManifestSha256":reference(target)['Sha256'],"StrategyPresetSha256":reference(preset)['Sha256'],
        "FirstDate":"2026-11-04","LastDate":"2026-11-04"},
        "SourceManifestPath":str(target.resolve()),"StrategyPresetPath":str(preset.resolve())}]
    (output/'REVIEW-ONLY-catalog-fragment.json').write_text(json.dumps(fragment,indent=2)+'\n',encoding='utf8')
    return proof


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ('source','executable','preset','output'):parser.add_argument('--'+name,type=Path,required=True)
    parser.add_argument('--expected-engine-sha256',required=True)
    args=parser.parse_args()
    print(json.dumps(build(args.source,args.executable,args.expected_engine_sha256,args.preset,args.output),indent=2))
