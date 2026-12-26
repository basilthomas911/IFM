"""Independent canonical data encoding; no application assemblies or evaluators."""
from pathlib import Path
import hashlib,importlib.util
ROOT=Path(__file__).resolve().parents[3]
spec=importlib.util.spec_from_file_location('sp02_reference',ROOT/'tools/backtesting/reference/es-daily-canonical-v1.py')
ref=importlib.util.module_from_spec(spec);spec.loader.exec_module(ref)
def project(x,outer=False):
 if isinstance(x,dict):
  if x.get('type')in{'Null','Boolean','String','Integer','Decimal','Float32','Float64','List','Map'}:return x
  d={}
  for k,v in x.items():
   if outer and k=='snapshotHash':continue
   if k=='exactText'and v is not None and x.get('numericType')in('Int64','Decimal'):d[k]={'type':'Integer'if x['numericType']=='Int64'else'Decimal','value':v}
   elif k=='bitsHex'and v is not None and x.get('numericType')in('Float32','Float64'):d[k]={'type':x['numericType'],'bitsHex':v}
   else:d[k]=project(v)
  return{'type':'Map','value':d}
 if isinstance(x,list):return{'type':'List','value':[project(i)for i in x]}
 return ref.project(x)
def digest(x,outer=False):return hashlib.sha256(ref.canonical(project(x,outer))).hexdigest()
def sha(p):return hashlib.sha256(Path(p).read_bytes()).hexdigest()
