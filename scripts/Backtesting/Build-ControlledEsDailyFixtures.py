"""Author labelled SYNTHETIC ES DBN mechanics fixtures. Never provider/history/P&L evidence.

Binary layouts match vendored dbn v3 and the already qualified C# SyntheticMbp10
fixture. Original contract definitions/calendar/history are referenced unchanged;
all executable quotes/trades and seed bars emitted here are synthetic controls.
"""
from __future__ import annotations
import argparse,datetime as dt,hashlib,json,struct
from pathlib import Path
UTC=dt.timezone.utc
SCALE=1_000_000_000; TICK=250_000_000

def ns(at): return int((at-dt.datetime(1970,1,1,tzinfo=UTC)).total_seconds())*SCALE+at.microsecond*1000

def metadata(schema,start,end):
 data=b'DBN\x03'+struct.pack('<I',120)+b'GLBX.MDP3'.ljust(16,b'\0')+struct.pack('<HQQQBBB H',schema,start,end,0,255,0,0,71)+bytes(53)+bytes(20)
 assert len(data)==128
 return data

def mbp(at,price,sequence,size=10):
 q=int(price*4)*TICK; event=ns(at); receive=event+1000
 head=struct.pack('<BBHIQqIBBBBQiI',92,10,1,10252,event,q,size,ord('T'),ord('B'),128,0,receive,1000,sequence)
 level=struct.pack('<qqIIII',q-TICK,q,100,100,1,1)
 row=head+level*10;assert len(row)==368
 return row

def bar(at,close,direction):
 q=int(close*4)*TICK; values=(q-direction*TICK,q+5*TICK,q-5*TICK,q,600)
 return struct.pack('<BBHIQqqqqQ',14,33,1,10252,ns(at),*values),values

def file_ref(path):return {'Path':str(path.resolve()),'Bytes':path.stat().st_size,'Sha256':hashlib.sha256(path.read_bytes()).hexdigest()}
def save(path,data):
 with path.open('xb') as f:f.write(data)

def scenario_knots(kind):
 if kind.startswith('afternoon-bull-fade-'):
  return [(18,30,0,6000),(18,31,0,5985),(18,32,0,6000),(18,33,0,6010.25),
      (18,34,0,6005 if kind.endswith('profit') else 6020.25)]
 if kind.startswith('afternoon-bear-extension-'):
  return [(18,30,0,6000),(18,31,0,5985),(18,32,0,5982),(18,32,30,5979),
      (18,32,40,5976),(18,32,50,5973),(18,33,0,5969.75),
      (18,34,0,5962.25 if kind.endswith('profit') else 5984.75)]
 # The original detector advances an upward structural anchor only above one
 # full threshold. The explicit extra tick establishes the later downward DC.
 if kind=='morning-bear':return [(14,30,0,6000),(14,31,0,6015.25),(14,32,0,6000),(14,33,0,5992.5),(14,34,0,5984.5)]
 if kind=='morning-bull':return [(14,30,0,6000),(14,31,0,5985),(14,32,0,6000),(14,33,0,6002.5),(14,34,0,6010.25)]
 if kind=='bull-fade':return [(18,0,0,6000),(18,1,0,5985),(18,2,0,6000),(18,30,0,6010.25),(18,31,0,6005)]
 if kind=='bear-extension':return [(18,29,0,6000),(18,29,10,5985),(18,29,20,5982),(18,29,25,5979),(18,29,30,5976),(18,29,40,5973),(18,29,50,5970),(18,29,55,5969.75),(18,30,0,5967),(18,31,0,5959.5)]
 raise ValueError('Unknown controlled scenario')

def additional_knots(kind):
 # Explicit synthetic exit coverage for the unchanged zero-slippage short bid
 # fill 5966.75: its existing 7.5-point target is 5959.25. The original final
 # 5959.50 knot does not cover that fill, so retain it and declare a later leg.
 return [(18,32,0,5959.00)] if kind=='bear-extension' else []

def business_prices(day,suffix,end,kind):
 """Synthetic inward one-tick quiet variance, never a new structural extreme.

 Declared knots remain exact. Between knots, alternate the held knot and one
 tick toward the preceding knot. The minute phase also alternates so both 15s
 and 1m closes retain variance; a repeating intraminute-only pattern would leave
 every minute close identical. No future market values enter this authoring rule.
 """
 changes={dt.datetime.combine(day,dt.time(h,m,s),UTC):v for h,m,s,v in scenario_knots(kind)+additional_knots(kind)}
 # The initial held level is the upper bound of every declared business path.
 # Until its first nonzero knot move, inward means one tick below 6000 even for
 # the bearish scenario; using its seed direction would invent a 6000.25 high.
 held=6000;direction=1
 at=suffix+dt.timedelta(seconds=1)
 while at<end:
  if at in changes:
   next_price=changes[at]
   if next_price!=held:direction=1 if next_price>held else -1
   held=next_price;price=held
  else:
   elapsed=int((at-suffix).total_seconds())
   price=held-direction*.25*((elapsed//15+elapsed//60)%2)
  yield at,price
  at+=dt.timedelta(seconds=1)

def author(base,output,kind,pressure_history=False):
 day=dt.date(2026,11,4);initial=dt.datetime(2026,11,3,23,tzinfo=UTC)
 morning=kind in ('morning-bull','morning-bear');afternoon=kind.startswith('afternoon-')
 hour=14 if morning else 18 if afternoon else 17; minute=0 if afternoon and pressure_history else 25 if morning or afternoon else 55
 suffix=dt.datetime.combine(day,dt.time(hour,minute),UTC);business=suffix+dt.timedelta(milliseconds=100)
 end=dt.datetime.combine(day,dt.time(14,35) if kind=='morning-bear' else dt.time(14,38) if morning else dt.time(18,35) if afternoon else dt.time(18,38),UTC)
 direction=-1 if kind in ('bear-extension','morning-bear') or kind.startswith('afternoon-bear-') else 1
 amplitude=24 if kind=='morning-bear' else 5 # ticks: authored 12-point true range for ATR>=10
 root=output/kind;root.mkdir(parents=True,exist_ok=False)
 warm_start=dt.datetime(2026,10,1,tzinfo=UTC);warm_end=suffix+dt.timedelta(minutes=5)
 count=int((warm_end-warm_start).total_seconds()/60);records=[];rows=[]
 for i in range(count):
  at=warm_start+dt.timedelta(minutes=i);close=6000-direction*((count-i+4)//5)*.25
  raw,values=bar(at,close,direction)
  if kind=='morning-bear':
   q=int(close*4)*TICK;values=(q-direction*TICK,q+amplitude*TICK,q-amplitude*TICK,q,600)
   raw=struct.pack('<BBHIQqqqqQ',14,33,1,10252,ns(at),*values)
  records.append(raw)
  rows.append({'hd':{'ts_event':str(ns(at)),'rtype':33,'publisher_id':1,'instrument_id':10252},**dict(zip(('open','high','low','close','volume'),map(str,values)))})
 original=root/'SYNTHETIC-controlled-warmup.ohlcv-1m.dbn';save(original,metadata(6,ns(warm_start),ns(warm_end))+b''.join(records));original_ref=file_ref(original)
 prepared=root/'SYNTHETIC-controlled-warmup.prepared.jsonl'
 with prepared.open('x',encoding='utf8',newline='\n') as f:
  for ordinal,row in enumerate(rows,1):f.write(json.dumps({'Version':1,'Dataset':'GLBX.MDP3','SourceSha256':original_ref['Sha256'],'Ordinal':ordinal,'Json':json.dumps(row,separators=(',',':'))},separators=(',',':'))+'\n')
 prepared_ref=file_ref(prepared)
 # Explicitly authored synthetic second candles (not inferred provider ticks).
 # Their minute aggregates exactly equal the declared synthetic minute candles,
 # so the normal archive merge can retain both resolutions without conflicts.
 second_start=suffix-dt.timedelta(hours=2);second_end=suffix;second_records=[];second_rows=[]
 for at_minute in (second_start+dt.timedelta(minutes=j) for j in range(120)):
  index=int((at_minute-warm_start).total_seconds()/60)
  close=6000-direction*((count-index+4)//5)*.25
  q=int(close*4)*TICK
  for second in range(60):
   at=at_minute+dt.timedelta(seconds=second)
   # A declared intraminute path keeps genuine synthetic 15s closing variance.
   # The original minute O/H/L/C/volume remains exactly unchanged.
   closing=q+(TICK if second<15 or 30<=second<45 else -TICK if second<30 else 0)
   opening=q-direction*TICK if second==0 else previous_second_close
   values=(opening,max(opening,closing,q+amplitude*TICK if second==15 else q),min(opening,closing,q-amplitude*TICK if second==30 else q),closing,10)
   previous_second_close=closing
   second_records.append(struct.pack('<BBHIQqqqqQ',14,32,1,10252,ns(at),*values))
   second_rows.append({'hd':{'ts_event':str(ns(at)),'rtype':32,'publisher_id':1,'instrument_id':10252},**dict(zip(('open','high','low','close','volume'),map(str,values)))})
 second_original=root/'SYNTHETIC-controlled-warmup.ohlcv-1s.dbn'
 save(second_original,metadata(5,ns(second_start),ns(second_end))+b''.join(second_records));second_original_ref=file_ref(second_original)
 second_prepared=root/'SYNTHETIC-controlled-warmup-second.prepared.jsonl'
 with second_prepared.open('x',encoding='utf8',newline='\n') as f:
  for ordinal,row in enumerate(second_rows,1):f.write(json.dumps({'Version':1,'Dataset':'GLBX.MDP3','SourceSha256':second_original_ref['Sha256'],'Ordinal':ordinal,'Json':json.dumps(row,separators=(',',':'))},separators=(',',':'))+'\n')
 second_prepared_ref=file_ref(second_prepared)
 second_source={'Dataset':'GLBX.MDP3','SourceSha256':second_original_ref['Sha256'],'PreparedPath':second_prepared_ref['Path'],'PreparedLength':second_prepared_ref['Bytes'],'PreparedSha256':second_prepared_ref['Sha256'],'Contract':'ES20261218','ProviderSymbol':'ESZ6','Instrument':10252,'Publisher':1,'CoverageStartUtc':second_start.isoformat(),'CoverageExclusiveEndUtc':second_end.isoformat(),'OriginalBarSeconds':1}
 knots=scenario_knots(kind)
 source=root/'SYNTHETIC-controlled-market.mbp-10.dbn';sequence=0;price=6000
 with source.open('xb') as f:
  f.write(metadata(2,ns(initial),ns(end)));at=initial
  while at<suffix:
   # Quiet native initialization still has genuine synthetic tick movement:
   # a quarter-point staircase keeps ATR positive and the chosen EMA stack
   # ordered, rather than manufacturing a flat zero-volatility seed.
   remaining=int((suffix-at).total_seconds()/60)
   price=6000-direction*((remaining+4)//5)*.25
   sequence+=1;f.write(mbp(at,price,sequence));at+=dt.timedelta(minutes=1)
  price=6000
  for at in (suffix,suffix+dt.timedelta(milliseconds=20)):
   sequence+=1;f.write(mbp(at,price,sequence))
  for at,price in business_prices(day,suffix,end,kind):
   sequence+=1;f.write(mbp(at,price,sequence))
 source_ref=file_ref(source)
 manifest=json.loads(json.dumps(base));manifest.update(ValueDate=str(day),InitialHistoryStartUtc=initial.isoformat(),BusinessStartUtc=business.isoformat(),BusinessExclusiveEndUtc=end.isoformat(),InitializationPublicationStartUtc=suffix.isoformat())
 manifest['MarketArchives']=[{**source_ref,'SourceId':'controlled-synthetic-es','NativeSource':1,'CoverageStartUtc':initial.isoformat(),'CoverageExclusiveEndUtc':end.isoformat()}]
 manifest['OriginalWarmup']=original_ref;manifest['AdditionalWarmup']=[{'Original':second_original_ref,'Prepared':second_source}]
 manifest['Warmup']={'Dataset':'GLBX.MDP3','SourceSha256':original_ref['Sha256'],'PreparedPath':prepared_ref['Path'],'PreparedLength':prepared_ref['Bytes'],'PreparedSha256':prepared_ref['Sha256'],'Contract':'ES20261218','ProviderSymbol':'ESZ6','Instrument':10252,'Publisher':1,'CoverageStartUtc':warm_start.isoformat(),'CoverageExclusiveEndUtc':warm_end.isoformat(),'OriginalBarSeconds':60}
 dataset=root/'SYNTHETIC-controlled-es-dataset-v1.json';save(dataset,(json.dumps(manifest,indent=2)+'\n').encode())
 receipt={'Version':1,'Scope':'SYNTHETIC_CONTROLLED_EXECUTION_MECHANICS_NOT_HISTORICAL_OR_PROFITABILITY','Scenario':kind,'MarketSynthetic':True,'WarmupSynthetic':True,'DefinitionsCalendarAndPriorHistory':'Existing original local references unchanged','PolicyRetuned':False,'PaidData':False,'LiveOrders':False,'OrdersCreated':False,'DatabaseWrites':False,'MarketRecords':sequence,'WarmupBars':count,'SecondWarmupBars':len(second_rows),'SecondWarmup':second_original_ref,'PreparedSecondWarmup':second_prepared_ref,'Dataset':file_ref(dataset),'Market':source_ref,'Warmup':original_ref,'PreparedWarmup':prepared_ref,'Knots':knots}
 receipt['QuietSpanVariance']={'Version':1,'TickPoints':.25,'Direction':'Inward toward preceding held knot; no new quiet-span high/low','Phase':'(elapsedSeconds//15 + elapsedSeconds//60) % 2','DeclaredKnotsPreserved':True,'Purpose':'Synthetic nonzero closed-bar variance; not historical or profitability evidence'}
 receipt['AdditionalKnots']=additional_knots(kind)
 receipt['AdditionalKnotsReason']='Explicit synthetic price leg to cover unchanged 7.5-point target from zero-slippage bid fill 5966.75, without altering original knots, exit rule or costs.' if additional_knots(kind) else None
 save(root/'fixture-provenance-v1.json',(json.dumps(receipt,indent=2)+'\n').encode());return receipt

def main():
 parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--base',type=Path,required=True);parser.add_argument('--output',type=Path,required=True);args=parser.parse_args()
 if args.output.exists():raise FileExistsError('Author a NEW fixture directory; never overwrite evidence.')
 base=json.loads(args.base.read_text());args.output.mkdir(parents=True)
 result=[author(base,args.output,kind) for kind in ('morning-bull','bull-fade','bear-extension')]
 save(args.output/'CONTROLLED-NOT-HISTORICAL.json',(json.dumps(result,indent=2)+'\n').encode());print(json.dumps([{'Scenario':r['Scenario'],'MarketRecords':r['MarketRecords'],'WarmupBars':r['WarmupBars'],'Dataset':r['Dataset']} for r in result],indent=2))
if __name__=='__main__':main()
