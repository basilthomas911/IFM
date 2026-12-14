"""Select peak seconds from every raw source; prepare isolated four-policy C# harness."""
import json, pathlib, datetime, hashlib
import numpy as np
from zoneinfo import ZoneInfo

ROOT=pathlib.Path(__file__).resolve().parents[2]
OUT=ROOT/'.test-results/es-four-strategy-bursts-20261212'
OUT.mkdir(parents=True,exist_ok=True)
plans=json.loads((ROOT/'.test-results/iti-atr-scaled-transfer-v1/plans.json').read_text())
tz=ZoneInfo('America/New_York')
best={}
for p in plans:
    if not p['Raw']: continue
    a=np.memmap(p['Output'],dtype=[('ns','<i8'),('price','<i4')],mode='r')
    date=p.get('Date') or next(iter(p['Calendar']))
    # Daily raw plans have one calendar entry.
    day=datetime.date.fromisoformat(date)
    year='2024-25' if day<datetime.date(2025,12,1) else '2025-26'
    for scope,h0,m0,h1,m1 in [('Morning',9,30,11,0),('EarlyAfternoon',13,30,15,0),('LateAfternoon',15,0,15,45)]:
        def ns(h,m): return int(datetime.datetime.combine(day,datetime.time(h,m),tz).timestamp()*1e9)
        lo,hi=np.searchsorted(a['ns'],[ns(h0,m0),ns(h1,m1)])
        seconds,counts=np.unique(a['ns'][lo:hi]//10**9,return_counts=True)
        if not len(counts): continue
        k=int(counts.argmax()); count=int(counts[k]); sec=int(seconds[k])
        if count>best.get((year,scope),{}).get('PeakTrades',0):
            best[year,scope]=dict(Key=p['Key'],Date=date,Label=f'{year}-{scope}',StartNs=(sec-2)*10**9,EndNs=(sec+3)*10**9,PeakTrades=count,PeakSecond=sec)
    del a
selected=list(best.values())
offers=json.loads((ROOT/'.test-results/es-four-strategy-morning-bear-dd2000-two-raw-years-v1/offers.json').read_text())
# Separate active-policy samples ensure the benchmark is not only idle burst processing.
for branch in ['MorningBull','MorningBearATR10DD2000','AfternoonBull','EarlyBearExtension']:
    pool=[o for o in offers if o['Branch']==branch]
    ranked=[]
    for o in pool:
        p=next(p for p in plans if p['Raw'] and o['Date'] in p['Calendar'])
        a=np.memmap(p['Output'],dtype=[('ns','<i8'),('price','<i4')],mode='r')
        start=o['SignalNs']-2*10**9;end=o['SignalNs']+3*10**9
        lo,hi=np.searchsorted(a['ns'],[start,end]);ranked.append((int(hi-lo),o,p,start,end));del a
    _,o,p,start,end=max(ranked,key=lambda x:x[0])
    selected.append(dict(Key=p['Key'],Date=o['Date'],Label=branch,StartNs=start,EndNs=end,PeakTrades=None,ExpectedPolicy=branch))
(OUT/'selection.json').write_text(json.dumps(selected,indent=2))

dest=ROOT/'research/EsDailyBurst/Runner';dest.mkdir(parents=True,exist_ok=True)
src=(ROOT/'research/EsDailyParity.Runner/Program.cs').read_text()
src=src[src.index('sealed class Replay'):].replace('sealed class Replay','sealed partial class Replay',1)
src=src.replace('Step(new(ordinal, ns, close, volume, evidence), atrReady);','var frame = new EsDailySourceFrame(ordinal, ns, close, volume, evidence);\n            Capture(frame, atrReady);\n            if (ns >= stopNs) break;\n            Step(frame, atrReady);')
src=src.replace('        Finish();\n    }','        Benchmark();\n    }',1)
src=src.replace('History = context.Context, PriorEligibleSessions','MorningBear = new(), History = context.Context, PriorEligibleSessions')
# Use the production ID rather than relying on an invented policy string.
src=src.replace('&& (decision.Policy == "ES.Daily.MorningBull.GuardedEntry.v1" || wave?.DcOrdinal == decision.DcOrdinal)\n                && target is not null && decision.TradeDirection * (target.Value - frame.Price) > 0;', '&& (decision.Policy is EsDailyPolicyIds.MorningBear or EsDailyPolicyIds.Morning || wave?.DcOrdinal == decision.DcOrdinal)\n                && (decision.Policy == EsDailyPolicyIds.MorningBear || target is not null && decision.TradeDirection * (target.Value - frame.Price) > 0);')
src=src.replace('frame.Ordinal, decision.TrailDistance, true, end);','frame.Ordinal, decision.TrailDistance, true, end, decision.Policy == EsDailyPolicyIds.MorningBear ? (date < new DateOnly(2026,7,1) ? 29.50m : 29.48m)/2 : 0);')
headers=(ROOT/'research/EsDailyParity.Runner/Program.cs').read_text().split('CultureInfo.CurrentCulture')[0]
headers+='using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;\n'
top='''CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var plans=Archive.Load();
var samples=JsonSerializer.Deserialize<Sample[]>(File.ReadAllText(".test-results/es-four-strategy-bursts-20261212/selection.json"),Archive.Json)!;
foreach(var sample in samples) { var replay=new Replay(plans.Single(p=>p.Key==sample.Key)){sample=sample}; replay.Run(); }
'''
(dest/'Program.cs').write_text(headers+top+src)
(dest/'Archive.cs').write_text((ROOT/'research/EsDailyParity.Runner/Archive.cs').read_text())
(dest/'Burst.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup>
<Reference Include="D:/CodexBuilds/IFM-es-daily-four-20261211/bin/TomasAI.IFM.Domain.Trade.IntegratedTests/release/*.dll"/>
<Reference Include="../../../.test-results/hmm-year-v1/build-kkt/FuturesItiHmm.Replay.dll"/>
</ItemGroup></Project>''')
print(json.dumps(selected,indent=2))
