"""Independently reproduce completed-second pressure from original native source frames."""
import math
N=1_000_000_000

def require(value,message):
    if not value:raise ValueError(message)

def calculate(frames,signal_ns,wave_direction):
    bars=[];unfinished=None;close=None;volume=0;previous=None
    for frame in frames:
        if frame['eventns']>signal_ns:break
        second=frame['eventns']//N*N
        if unfinished is not None and second>unfinished:
            end=unfinished+N
            bars.append(dict(end=end,close=close,volume=volume,change=0 if previous is None else abs(close-previous['close']),
                gap=volume if previous is None or end-previous['end']>60*N else 0))
            previous=bars[-1]
        if second!=unfinished:volume=0
        unfinished=second;close=float(frame['price']);volume+=float(frame['size'])
    require(bars,'Original completed-second pressure bars required.')
    start=signal_ns-30*N;baseline=signal_ns-1830*N
    coverage=max(0,(start-max(baseline,bars[0]['end']-N))/N)
    window=[b for b in bars if start<b['end']<=signal_ns]
    baseline_volume=sum(b['volume']for b in bars if baseline<b['end']<=start)
    v=sum(b['volume']for b in window);rate=baseline_volume/coverage if coverage>=900 else 0
    preceding=next((b for b in reversed(bars)if b['end']<=start),bars[0]);variation=sum(b['change']for b in window)
    efficiency=wave_direction*(window[-1]['close']-preceding['close'])/variation if variation and window else 0
    return dict(coverage=coverage,activity=v/30/rate if rate else None,efficiency=efficiency,
        gap=sum(b['gap']for b in window)/v if v else None,maximum=bars[-1]['end'],baselinebars=sum(1 for b in bars if baseline<b['end']<=start))

def verify(decision,frames):
    pressure=decision['pressure'];actual=calculate(frames,decision['signalns'],decision['wavedirection'])
    require(pressure['qualified'] is True and pressure['historyqualified'] is True and pressure['coverageseconds']>=1800,
        'Full qualified pressure and genuine historical failure context required.')
    require(actual['coverage']==1800 and actual['baselinebars']==1800 and actual['maximum']==pressure['maximumsourcens']<=decision['signalns'],
        'Complete original 1800-second baseline and causal signal window required.')
    for expected,key in [('coverageseconds','coverage'),('activity','activity'),('efficiency','efficiency'),('gapvolumeshare','gap')]:
        require(pressure[expected] is not None and actual[key] is not None and math.isfinite(float(pressure[expected]))
            and math.isclose(float(pressure[expected]),actual[key],rel_tol=1e-9,abs_tol=1e-9),'Original pressure reproduction differs: '+expected)
    severity=pressure['failureseverity']
    require(severity is not None and math.isfinite(float(severity)) and actual['activity']>=1 and actual['gap']<=.05,'Finite genuine failure context and relative activity required.')
    reason='BaselineOutsideFailureState' if severity<.5 else 'BaselinePressureCompatible'
    require(decision['reason']==reason and not decision['reason'].startswith('BaselineFallback'),'No fallback may qualify the full-pressure case.')
    require(severity<.5 or (actual['efficiency']<.5 if decision['tradedirection']==-decision['wavedirection'] else actual['efficiency']>.10),
        'H2 pressure policy rejects this original signal.')
    return dict(QualifiedPressureSourceVerified=True,BaselineCoverageSeconds=1800,BaselineOriginalSeconds=1800,
        RelativeActivity=str(actual['activity']),Efficiency=str(actual['efficiency']),FailureSeverity=str(severity),PressureDecisionReason=decision['reason'])

def verify_history_context(decision,fixture):
    sessions=sorted([entry['result']['summary']for entry in fixture['entries']
        if entry['key']<fixture['valuedate'] and entry['result']['summary']['eligible']],key=lambda row:row['date'])[-5:]
    require(len(sessions)==5,'Five eligible prior original sessions required.')
    clock=0 if decision['wavedirection']==1 else 1
    waves=[wave for session in sessions for wave in session['waves']
        if wave['clock']==clock and wave['direction']==decision['wavedirection'] and wave['resolved']]
    require(waves and all(session['date']<fixture['valuedate'] for session in sessions),'Resolved causal prior waves required.')
    failed=sum(not wave['reachedextension']for wave in waves);severity=failed/len(waves)
    require(math.isclose(float(decision['pressure']['failureseverity']),severity,rel_tol=1e-12,abs_tol=1e-12),
        'Historical failure severity differs from the original prepared features.')
    return dict(HistoricalFailureContextVerified=True,PriorEligibleSessions=[row['date']for row in sessions],
        PriorResolvedWaves=len(waves),PriorFailedWaves=failed,HistoricalFailureSeverity=str(severity))
