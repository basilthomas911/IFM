from pathlib import Path
import re,json
r=Path(__file__).resolve().parents[2];d=r/'TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/Messaging';rows=[]
methods='PublishAsync|RequestAsync|CreateOrUpdateStreamAsync|CreateOrUpdateConsumerAsync|GetStreamAsync|GetConsumerAsync|DeleteStreamAsync|DeleteConsumerAsync|SubscribeCoreAsync|AckAsync|NakAsync|AckProgressAsync|AckTerminateAsync|ReplyAsync|ConsumeAsync|FetchAsync|ListConsumersAsync'
for p in (r/'TomasAI.IFM.Framework.Messaging.Nats').glob('*.cs'):
 if p.name in ['NatsConnectionManager.cs','NatsJSDurableReplayQueue.cs','NatsTransportOverload.cs']:continue
 try:s=p.read_text(encoding='utf-8-sig')
 except UnicodeDecodeError:s=p.read_text(encoding='cp1252')
 pattern=re.compile(r'\b([A-Za-z_]\w*(?:!?\.[A-Za-z_]\w*)*)!?\.('+methods+r')(?:<[^;()]+?>)?\(');matches=[]
 for m in pattern.finditer(s):
  i=m.end();depth=1;quote=None;escape=False
  while i<len(s) and depth:
   c=s[i]
   if quote:
    if escape:escape=False
    elif c=='\\':escape=True
    elif c==quote:quote=None
   elif c in ['"',"'"]:quote=c
   elif c=='(':depth+=1
   elif c==')':depth-=1
   i+=1
  if depth==0:matches.append((m.start(),i,m[1],m[2]))
 for start,end,receiver,method in reversed(matches):
  call=s[start:end];opening=call.index('(',call.index('.'+method));args=call[opening+1:-1]
  parts=[];last=0;depth=0;quote=None;escape=False
  for n,c in enumerate(args):
   if quote:
    if escape:escape=False
    elif c=='\\':escape=True
    elif c==quote:quote=None
   elif c in ['"',"'"]:quote=c
   elif c in '([{':depth+=1
   elif c in ')]}':depth-=1
   elif c==',' and depth==0:parts.append(args[last:n]);last=n+1
  parts.append(args[last:])
  def expr(x):return re.sub(r'^\s*[A-Za-z_]\w*\s*:\s*','',x).strip()
  def rearg(count,names):
   result=parts.copy()
   for index in range(count):
    label=re.match(r'^(\s*[A-Za-z_]\w*\s*:\s*)',result[index]);result[index]=(label[1] if label else '')+names[index]
   return call[:opening+1]+','.join(result)+')'
  if method in ['ConsumeAsync','FetchAsync','ListConsumersAsync']: replacement=f'NatsAccessRoute.Enumerate({receiver}!,()=>'+call+')'
  elif method in ['PublishAsync','RequestAsync','SubscribeCoreAsync']:
   op={'PublishAsync':'publish','RequestAsync':'request','SubscribeCoreAsync':'subscribe'}[method]
   replacement=f'NatsWireResourceAccess.SubjectAsync({receiver}!,"{op}",'+expr(parts[0])+',__wireSubject=>'+rearg(1,['__wireSubject'])+')'
  elif method=='CreateOrUpdateStreamAsync':replacement=f'NatsWireResourceAccess.StreamAsync({receiver}!,'+expr(parts[0])+',__wireConfig=>'+rearg(1,['__wireConfig'])+')'
  elif method=='CreateOrUpdateConsumerAsync':replacement=f'NatsWireResourceAccess.ConsumerAsync({receiver}!,'+expr(parts[0])+','+expr(parts[1])+',(__wireStream,__wireConfig)=>'+rearg(2,['__wireStream','__wireConfig'])+')'
  elif method in ['GetStreamAsync','DeleteStreamAsync']:replacement=f'NatsWireResourceAccess.StreamLookupAsync({receiver}!,"'+('stream-read' if method=='GetStreamAsync' else 'stream-write')+'",'+expr(parts[0])+',__wireStream=>'+rearg(1,['__wireStream'])+')'
  elif method in ['GetConsumerAsync','DeleteConsumerAsync']:replacement=f'NatsWireResourceAccess.ConsumerLookupAsync({receiver}!,"'+('consumer-read' if method=='GetConsumerAsync' else 'consumer-write')+'",'+expr(parts[0])+','+expr(parts[1])+',(__wireStream,__wireConsumer)=>'+rearg(2,['__wireStream','__wireConsumer'])+')'
  elif method in ['AckAsync','NakAsync','AckProgressAsync','AckTerminateAsync','ReplyAsync']:replacement=f'NatsWireResourceAccess.MessageAsync({receiver}!,"'+('reply' if method=='ReplyAsync' else 'ack')+'",()=>'+call+')'
  else:replacement=f'NormalEffectAccess.InvokeAsync("nats-wire",NatsAccessRoute.Of({receiver}!),"write",()=>'+call+')'
  s=s[:start]+replacement+s[end:]
 if matches:
  (d/p.name).write_text('using TomasAI.IFM.Application.Backtesting.CaseAccess;\nusing TomasAI.IFM.Framework.Messaging.NatsJetStream;\n'+s);rows.append(dict(path=p.name,calls=len(matches)))

p=d/'Messaging.AccessOverlay.csproj';s=p.read_text();s=re.sub(r'NatsConnectionManager.cs[^"]*"','NatsConnectionManager.cs;'+ ';'.join('../../TomasAI.IFM.Framework.Messaging.Nats/'+x['path'] for x in rows)+'"',s);p.write_text(s);(d/'guarded-wire-inventory.json').write_text(json.dumps(rows,indent=2));print(sum(x['calls'] for x in rows),len(rows))
