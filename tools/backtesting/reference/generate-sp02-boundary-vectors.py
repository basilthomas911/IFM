"""Independent IEEE-754 input fidelity vectors; does not implement a strategy evaluator."""
import hashlib, json, math, struct
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
cutoffs={
 'MorningBull.Guard.AtrRatioQ40':0.6487870942005761,
 'MorningBull.Guard.ReversalEfficiencyQ40':0.03804545454545455,
 'MorningBull.Guard.VwapDistanceTQ80':0.6433920774473518,
 'MorningBull.Guard.RthReturnTQ80':1.4300000000000004,
 'MorningBull.Guard.First15DownsideTQ60':0.15,
 'MorningBull.H2.Severity':0.5,
 'MorningBull.Pressure.Activity':1.0,
 'MorningBull.Pressure.ContinuationEfficiency':0.1,
 'MorningBull.Pressure.MaximumLongGapShare':0.05,
}
vectors=[]
for name,cutoff in cutoffs.items():
    for relation,value in [('Below',math.nextafter(cutoff,-math.inf)),('Equal',cutoff),('Above',math.nextafter(cutoff,math.inf))]:
        raw=struct.pack('>d',value); encoded=b'F'+raw
        vectors.append({'name':name+'.'+relation,'cutoffBitsHex':struct.pack('>d',cutoff).hex(),'node':{'type':'Float64','bitsHex':raw.hex()},'relation':relation,'expectedHex':encoded.hex(),'expectedSha256':hashlib.sha256(encoded).hexdigest()})
out={'encodingVersion':'EsDailyCanonical.v1','origin':'Independent Python math.nextafter/struct; no C# encoder or strategy outputs','scope':'Original binary64 input fidelity at selected Morning Bull boundaries; not evaluator policy qualification','vectors':vectors}
(ROOT/'tools/backtesting/fixtures/es-daily-snapshot/v1/boundary-vectors.json').write_text(json.dumps(out,indent=2)+'\n')
print(f'Wrote {len(vectors)} independent boundary input vectors.')
