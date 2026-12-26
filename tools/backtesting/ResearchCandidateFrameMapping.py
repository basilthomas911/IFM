"""Offline one-to-many source-frame mapping. Never selects by expected outcome."""
import hashlib,json

def select_first_owned(matches,events,timeline,actual_context=None):
 if len(matches)!=2:raise ValueError('Exactly two genuine ITI publications required')
 ordered=[];seen=set();clocks=set();frame_keys=set()
 for snapshot,payload,selection in matches:
  identity=snapshot['identity'];hash=snapshot['snapshotHash'];gid=identity['groupId'];trigger=identity['originalTriggerId']
  if trigger in seen:raise ValueError('Duplicate trigger identity')
  seen.add(trigger)
  source=[e for e in events if e['groupId']==gid]
  if len(source)!=1 or source[0]['sourceKind']!='HistoricalModeledItiDerivation':raise ValueError('Missing genuine source publication')
  source=source[0];clocks.add(source['nativeClock']);cut=snapshot['observationCut']['value']
  frame_keys.add((identity['namespace'],identity['evaluationScopeId'],identity['strategyCode'],
   cut['sourceEpoch']['value'],source['originalRow'],source['originalEventNs']))
  if int(cut['sourceOrdinal']['value']['exactText'])!=source['originalRow']:raise ValueError('Source ordinal conflict')
  if int(cut['exchangeEventNs']['value']['exactText'])!=source['originalEventNs']:raise ValueError('Source time conflict')
  captures=[e for e in timeline if e['Phase']=='CapturedFourBeforeEnqueue' and hash in e['Fingerprint'].split('/')]
  if len(captures)!=1:raise ValueError('Missing unique captured source batch')
  phases=[e for e in timeline if e['SourceKey']==captures[0]['SourceKey']]
  required=['CapturedFourBeforeEnqueue','Enqueued','DispatchStarted','DispatchFinished','WorkerCompletionObserved','ReplayBarrierCompleted']
  if len(phases)!=6 or {e['Phase']for e in phases}!=set(required):raise ValueError('Incomplete owned batch timeline')
  seq=[next(e['Sequence']for e in phases if e['Phase']==name)for name in required]
  if seq!=sorted(seq) or len(set(seq))!=6:raise ValueError('Invalid owned batch order')
  completion=next(e for e in phases if e['Phase']=='WorkerCompletionObserved')['Detail']
  if completion['Disposition']!='Completed' or completion['FailureCategory'] is not None:raise ValueError('Batch did not complete')
  ordered.append((seq[2],seq[3],snapshot,payload,selection,source,trigger))
 if len(frame_keys)!=1 or clocks!={'Bull','Bear'}:raise ValueError('Not two distinct clocks at one original source frame')
 ordered.sort(key=lambda item:item[0]);first,second=ordered
 if first[1]>=second[0]:raise ValueError('Overlapping source workflows')
 for name in ['wave','pressure','history']:
  if first[3][name]!=second[3][name]:raise ValueError('Different immutable candidate input: '+name)
 target=first[2]['identity']['strategyCode']
 def consumption(item):
  selection=item[4]
  if selection is None:raise ValueError('Missing selection evidence')
  evidence=selection.get('groupEvidence')
  rows=[x for x in evidence['consumptionOutcomes'] if x['strategyCode']==target]
  if len(rows)!=1:raise ValueError('Missing unique opportunity consumption')
  return rows[0]
 one=consumption(first);two=consumption(second)
 if first[4]['businessDecision']=='Selected' and one['disposition']=='Consumed':
  if second[4]['businessDecision']!='NotEligible' or second[4]['reasonCode']!='TS.OPPORTUNITY_CONSUMED' or two['disposition']!='AlreadyConsumed':raise ValueError('Unexplained follow-up selection')
  followup='AlreadyConsumed'
 elif first[4]['businessDecision']=='NotEligible' and first[4]['reasonCode']=='TS.RejectFadeStrongWavePressure' and one['disposition']=='Closed':
  if target!='AfternoonBullFade' or second[4]['businessDecision']!='NotEligible' or second[4]['reasonCode']!='TS.RejectFadeStrongWavePressure' or two['disposition']!='AlreadyClosed':raise ValueError('Unexplained closed follow-up selection')
  if actual_context is None:raise ValueError('Missing actual closed-pair operator/instruction context')
  for item in ordered:
   context=actual_context.get(item[2]['snapshotHash'])
   if context is None or context['prepared']!=[]:raise ValueError('Closed pair has missing context or prepared instruction')
   decisions=context['decisions'];expected={'RegimeDiscovery':('Eligible','RD.ELIGIBLE'),'MarketCondition':('Eligible','MC.AVAILABLE'),'TradeSelection':('NotEligible','TS.RejectFadeStrongWavePressure'),'OrderComposition':('BlockedByUpstream','PIPELINE.UPSTREAM_BLOCKED'),'RiskManagement':('BlockedByUpstream','PIPELINE.UPSTREAM_BLOCKED')}
   if len(decisions)!=5 or {d['operator']for d in decisions}!=set(expected):raise ValueError('Incomplete actual closed-pair operators')
   for decision in decisions:
    if decision['snapshotHash']!=item[2]['snapshotHash'] or (decision['businessDecision'],decision['reasonCode'])!=expected[decision['operator']]:raise ValueError('Unexplained actual closed-pair operator')
   if next(d for d in decisions if d['operator']=='TradeSelection')!=item[4]:raise ValueError('Closed-pair selection/context conflict')
  followup='AlreadyClosed'
 else:raise ValueError('First actual evaluation did not consume or prove the qualified pressure closure')
 if one['opportunityKey']!=two['opportunityKey'] or one['receipt']!=two['receipt']:raise ValueError('Different opportunity or prior receipt')
 receipt=one['receipt']
 if receipt['status']!='Present' or receipt['value']['sourceId']['value']!='ProcessLocalOpportunityOwner':raise ValueError('No actual volatile receipt')
 if receipt['value']['sourceVersion']['value']!='EsDailyVolatileClaim.v1' or receipt['value']['streamId']['value']!=one['opportunityKey']:raise ValueError('Wrong actual receipt identity')
 for item in ordered:
  checks=(item[4].get('candidateAssessment')or{}).get('checks',[])
  pressure=[c['actual']for c in checks if c['ruleCode']=='TS.PRESSURE_OUTCOME' and c['state']=='Performed']
  if len(pressure)!=1:raise ValueError('Missing returned pressure assessment')
  if item is first:outcome=pressure[0]
  elif pressure[0]!=outcome:raise ValueError('Different returned pressure outcome')
 if followup=='AlreadyClosed' and outcome!={'type':'Map','value':{'keep':{'type':'Boolean','value':False},'reason':{'type':'String','value':'RejectFadeStrongWavePressure'}}}:raise ValueError('Closed-pair pressure outcome is not the qualified rejection')
 proof=dict(Contract='ResearchSourceFrameFirstOwnedMapping.v2',Method='FirstOwnedDispatch.NotExpectedOutcome',
  ChosenSnapshotHash=first[2]['snapshotHash'],ChosenOriginalTriggerId=first[6],
  SourceRow=first[5]['originalRow'],SourceNs=first[5]['originalEventNs'],
  OriginalPublicationsRetained=2,FollowupSnapshotHash=second[2]['snapshotHash'],FollowupOriginalTriggerId=second[6],
  FirstDispatchStart=first[0],FirstDispatchEnd=first[1],FollowupDispatchStart=second[0],
  SameImmutableWavePressureHistory=True,SameReturnedPressureOutcome=True,OpportunityKey=one['opportunityKey'],
  SamePriorReceipt=one['receipt'],Followup=followup,ActualNoPreparedInstructionsVerified=followup=='AlreadyClosed',RuntimeChanged=False,ExpectedOutcomeConsulted=False)
 return (first[2],first[3],first[4]),proof
