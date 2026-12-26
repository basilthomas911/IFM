import json,math,struct,importlib.util,pathlib
ROOT=pathlib.Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location("projection",pathlib.Path(__file__).with_name("Prepare-ResearchTradeComparison.py"));p=importlib.util.module_from_spec(spec);spec.loader.exec_module(p)
def recorded_numeric_differences(trade,candidate,known):
 if candidate['ObservableCandidateFieldsParity']!='ExactMatch':return []
 differences=[]
 for t in trade['trades']:
  if t['mappingDisposition']!='ExactIdentityMapping':return []
  for d in t['differences']:
   if d['verdict']=='ExactMatch':continue
   if d['verdict']=='NotQualifiedForScope' and d['layer'] in ['Snapshot','Operators','Instructions']:continue
   if d['layer']!='Opportunity' or d['field']!='Opportunity.LockedThreshold' or d['verdict']!='UnexplainedMismatch':return []
   if 'Original' in known and (d['expected']!=known['Original'] or d['actual']!=known['Current']):return []
   expected=float(d['expected']);actual=float(d['actual'])
   if not math.isfinite(expected) or not math.isfinite(actual) or expected<=0 or actual<=0:return []
   eb=struct.unpack('>Q',struct.pack('>d',expected))[0];ab=struct.unpack('>Q',struct.pack('>d',actual))[0]
   if abs(eb-ab)!=known.get('UlpDistanceExactly',known.get('UlpDistance')):return []
   differences.append(dict(Field=d['field'],Original=d['expected'],Current=d['actual'],OriginalFloat64Bits=f'{eb:016x}',CurrentFloat64Bits=f'{ab:016x}',UlpDistance=abs(eb-ab),LegacyOfferId=t['legacyOfferId'],ActualOpportunityKey=t['actualOpportunityKey'],Verdict='RecordedNumericDifference',Cause='Unestablished; requires separately pinned source lineage',ToleranceApplied=False))
 return differences

def assess_report(path,disposition_path,disposition_sha):
 pin=p.pin(disposition_path);assert pin['sha256']==disposition_sha and disposition_sha in ['93d0acece0e0a7ce79be575795a2a4ebbcb260b013676c27b115544cc2944421','9d1d53fcfc17471c7be86654464b71981b3ff15d058ae249da51bcd2108bee86']
 disposition=p.load(disposition_path)
 assert disposition['Contract']=='ResearchNumericDifferenceReportingDisposition.v1'
 assert disposition['NoNumericTolerance'] and disposition['RawStrictVerdictsRemainUnchanged']
 lineage_path=ROOT/'.artifacts/research-parity-v15/feb3-strict-threshold-diagnostic-v1.json'
 assert p.pin(lineage_path)['sha256']=='75c28dcadf0acf5ef8c7932324767d5ee70fea1eebd91ed012109d23a5bd33d4'
 lineage=p.load(lineage_path);assert lineage['DecimalAtr14ExactlyEqual'] and lineage['UlpDistance']==1 and not lineage['SourceOrStrategyChanged']
 result=p.load(path);trade=p.load(p.readpin(result['TradeReport']))['result'];candidate=p.load(p.readpin(result['CandidateReport']))
 scope=result['LegacyComparisonCoverage']['Scope'];actual=result['Actual']
 category=disposition.get('DiagnosticRoutingCategory')
 if category:assert category['Field']=='Opportunity.LockedThreshold' and category['UlpDistanceExactly']==1 and category['CandidateFields']=='ExactMatch' and category['AllOtherRequestedObservableFields']=='ExactMatch'
 numeric=recorded_numeric_differences(trade,candidate,category or disposition['ObservedCase']) if category or result['Date']==disposition['ObservedCase']['Date'] else []
 for item in numeric:
  if result['Date']=='2025-02-03' and item['Original']==disposition['ObservedCase']['Original'] and item['Current']==disposition['ObservedCase']['Current']:
   item['LineageEvidence']=p.pin(lineage_path)
   item['Cause']='Exact decimal ATR agrees; downstream binary64 publication/DC lock differs by one ULP. Specific historical binary/JIT cause remains unproved.'
  elif result['Date']=='2025-04-15':
   apr_path=ROOT/'.artifacts/research-parity-v15/apr15-strict-threshold-diagnostic-v1.json'
   assert p.pin(apr_path)['sha256']=='24e991f845bdedda7c8f04a9923404db0030c2ae1cf9679cb9dfdb9961c825cb'
   rows=p.load(apr_path)['Cases'];matched=[x for x in rows if x['OriginalThreshold']==item['Original'] and x['ActualThreshold']==item['Current']]
   if len(matched)==1 and matched[0]['DecimalAtrExactlyEqual']:
    item['LineageEvidence']=p.pin(apr_path);item['Cause']='Exact decimal ATR agrees; downstream binary64 publication/DC lock differs by one ULP. Specific historical binary/JIT cause remains unproved.'
  else:item['Cause']='Untraced; no claim of identical intermediate decimal or historical binary cause without source-specific evidence.'
 verified=actual['UnexpectedTechnicalStops']==0 and actual['CompleteFlat'] and actual['AllFiveExplained'] and result['NoFinancialEffects']
 return dict(Contract='ResearchReadOnlyReviewDisposition.v1',OriginalReview=p.pin(path),ReportingDisposition=pin,
  OriginalPassed=result['Passed'],StrictEligibleFieldParity=None if scope=='LegacyStudyExcluded' else result['Passed'],
  CurrentExecutionVerified=verified,RecordedNumericDifferences=numeric,EconomicDiscreteFieldsExact=bool(numeric),
  ReviewContinues=verified and (result['Passed'] or bool(numeric)),
  ReviewDisposition='LegacyStudyExcluded' if scope=='LegacyStudyExcluded' else 'RecordedNumericDifference' if numeric else 'ExactObservableScope' if result['Passed'] else 'UnexpectedDifference',
  RawObservableResearchParity=result['ObservableResearchParity'],RawVerdictsChanged=False,ComparisonFieldsDropped=False,ToleranceApplied=False)
