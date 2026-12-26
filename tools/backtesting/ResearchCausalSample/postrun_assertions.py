"""Separate post-run expectations from original source. Never imported by the producer."""
import argparse,csv,hashlib,importlib.util,json,pathlib,struct
ROOT=pathlib.Path(__file__).resolve().parents[3]
def main():
 p=argparse.ArgumentParser();p.add_argument("--sample-root",type=pathlib.Path,required=True);p.add_argument("--output-root",type=pathlib.Path,required=True);a=p.parse_args();out=a.output_root.resolve();out.mkdir(parents=True,exist_ok=False)
 case=json.loads((a.sample_root/"case-first-group.json").read_bytes());inventory=(a.sample_root/"source-inventory.json").read_bytes();source=json.loads(inventory);row=int(case["scenario"][0]["sourceSequence"]["exactText"]);date=source["OriginalPlan"]["FirstDate"]
 spec=importlib.util.spec_from_file_location("preserved",ROOT/"tools/backtesting/ResearchPreservedReport/preserved_research_report.py");m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);archive=m.Archive(ROOT/".artifacts/sp14","6818e56332cb50ac3d01716149ea3f4eb75f184f732979a8b174559f2b73fc50",536870912)
 raw=archive.reference(source["SourcePins"]["raw12"]["OriginalPath"]);csv_pin=archive.reference(source["SourcePins"]["trades"]["OriginalPath"])
 with archive.verify(raw).open("rb") as stream:stream.seek((row-1)*12);ns,quarters=struct.unpack("<qi",stream.read(12))
 with archive.verify(csv_pin).open("r",encoding="utf-8-sig",newline="") as stream:
  for ordinal,item in enumerate(csv.DictReader(stream),1):
   if ordinal==row:original=item;break
  else:raise ValueError("Missing independent original CSV row")
 if int(original["event_ns"])!=ns:raise ValueError("Independent source time conflict")
 expected=[("price-bits","/trigger/value/price/value/bitsHex",struct.pack(">d",quarters/4).hex(),raw["Sha256"]),("exchange-ns","/observationCut/value/exchangeEventNs/value/exactText",str(ns),raw["Sha256"]),("raw-row","/observationCut/value/sourceOrdinal/value/exactText",str(row),raw["Sha256"]),("observed-size","/trigger/value/size/value/exactText",original["size"],csv_pin["Sha256"])]
 assertions=[]
 for target in ["MorningBull","MorningBear","AfternoonBullFade","AfternoonBearExtension"]:
  for label,pointer,value,digest in expected:assertions.append({"assertionId":target+"."+label,"layer":"PreservedSourceFields","target":target,"operator":None,"readSnapshot":True,"jsonPointer":pointer,"expected":{"type":"String","value":value},"expectedArtifactSha256":digest,"qualification":{"scope":"PreservedSourceFields","sourcesComplete":True,"modeledSourceUsed":False,"qualificationReceiptSha256":hashlib.sha256(inventory).hexdigest()},"reviewedDifferenceReference":None})
 (out/"source-field-assertions.json").write_text(json.dumps(assertions,indent=2)+"\n")
 refs=[]
 for suffix,datasets in m.REFERENCES.values():
  pin=archive.suffix(suffix);saved=archive.json(pin)
  for dataset in datasets:
   records=saved[dataset];dates=[str(x["Date"]) for x in records];selected=[x for x in records if str(x["Date"])==date]
   refs.append({"OriginalReference":m.pin(pin),"Dataset":dataset,"AcceptedRecords":len(records),"ReferenceFirstAcceptedDate":min(dates),"ReferenceLastAcceptedDate":max(dates),"SelectedDate":date,"SelectedAcceptedRecords":selected,"SelectedCount":len(selected),"AcceptedOnlyNotFullPerItiDecisionPopulation":True,"NoAcceptedRecordDoesNotProveNoTrade":True})
 (out/"legacy-reference-scope.json").write_text(json.dumps({"Schema":"SP15.AssertionsOnly.LegacyReferenceScope.v1","NeverProducerInput":True,"Records":refs,"LegacyStrategyExecutionPnlParity":"NotQualifiedForScope: no complete original per-ITI decision/offer trace established"},indent=2,default=str)+"\n")
 print(json.dumps({"SourceAssertions":len(assertions),"RawOrdinal":row,"Date":date,"LegacySelectedRecords":[r["SelectedCount"] for r in refs],"StrategyExecuted":False}))
if __name__=="__main__":main()
