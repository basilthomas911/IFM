import copy,hashlib,json,pathlib,sys
old_root,new_root,output=map(pathlib.Path,sys.argv[1:4]);old=json.loads((old_root/'case.json').read_text());new=json.loads((new_root/'case.json').read_text())
for before,after in zip(old['snapshots'],new['snapshots'],strict=True):
    a,b=copy.deepcopy(before),copy.deepcopy(after)
    for s in (a,b):
        for key in ('builderVersion','evaluationId','evaluationScopeId','groupId','snapshotId'):s['identity'].pop(key)
        s.pop('snapshotHash')
        config=s['configuration']['value']
        for key in ('contentSha256','fundingSettings','riskPolicy'):config.pop(key)
        s['configuration'].pop('sourceReceipt')
        recipe=s['extensions']['ES.Daily.ResolvedProtectionConstruction.v1']['value']
        for key in ('configurationSha256','contentHash'):recipe.pop(key)
        auth=s['extensions']['ES.Daily.CapturedRiskSizingAuthority.v1']['value']
        for key in ('evaluationScopeId','producerVersion'):auth.pop(key)
        for key in ('availableCash','riskCapital','perTradeLossBudget'):auth['authority']['value'].pop(key)
        s['extensions'].pop('ES.Daily.ResolvedRiskPolicy.v1')
        for key in ('cash','availableCapital'):s['financialObservation']['value'].pop(key)
    assert a==b,'Unapproved strategy fact changed during funding revision'
    old_policy=json.loads(before['extensions']['ES.Daily.ResolvedRiskPolicy.v1']['value']['payloadJson']['value']);new_policy=json.loads(after['extensions']['ES.Daily.ResolvedRiskPolicy.v1']['value']['payloadJson']['value'])
    expected=old_policy|{'Version':old_policy['Version']+1,'MarginPerGrossContract':50000}
    assert new_policy==expected and new_policy['VariationReservePerGrossContract']==1000 and new_policy['FeePerGrossContract']==1
    assert after['configuration']['sourceReceipt']['sourceId']['value']=='SyntheticControlled.SP12.FundingConfiguration'
    assert after['configuration']['sourceReceipt']['payloadSha256']==after['configuration']['value']['contentSha256']
    assert after['extensions']['ES.Daily.ResolvedProtectionConstruction.v1']['value']['configurationSha256']['value']==after['configuration']['value']['contentSha256']['value']
    auth=after['extensions']['ES.Daily.CapturedRiskSizingAuthority.v1']['value']['authority']['value']
    assert auth['availableCash']['value']=='100000' and auth['riskCapital']['value']=='100000' and auth['perTradeLossBudget']['value']=='5000'
    for key in ('cash','availableCapital'):
        money=after['financialObservation']['value'][key]['value'];assert money['exactText']=='100000' and money['unit']=='USD' and money['numericType']=='Decimal'
original_sha=hashlib.sha256((new_root/'assertions/independent-expected.json').read_bytes()).hexdigest();assert original_sha=='0b461918355f78d807718617125b572ede91c9ad9be50fddfadf2e1bea21afef'
supplement=json.loads((new_root/'assertions/financial-funding-supplement.json').read_text());assert supplement['netPnl']==(6010.25-6002.25)*50-2==398 and supplement['endingCash']==100398 and supplement['minimumFunding']==50000+1000+1==51001
plan=json.loads((new_root/'sources/causal-release-plan.json').read_text());tape=json.loads((new_root/'sources/complete-future-tape.json').read_text());assert len(plan['records'])==len(tape['records'])==64
names={x['name'] for x in new['barriers']};assert len(names)==5
for raw,step in zip(tape['records'],plan['records'],strict=True):
    assert step['originalRawOrdinal']==raw['ordinal'] and step['originalRawSha256']==raw['hash'] and step['originalReceiveNs']==raw['receiveNs']
    for gate in ('requireBefore','requireAfter'):
        if step[gate] is not None:assert step[gate] in names
    if raw['action']=='T':assert step['requireAfter']=='ActualNativeApplyAckAndOriginalSourceCommittedThenMonitorJoined'
    if raw['ordinal']==1408:assert step['requireBefore']=='OpeningSubmissionCommitted'
    if raw['ordinal']==1409:assert step['requireBefore']=='OpeningFillAndCommissionAccountingCommitted'
    if raw['ordinal']==1470:assert step['requireBefore']=='ClosingSubmissionCommitted'
    if raw['ordinal']==1471:assert step['requireAfter']=='ClosingFillCommissionAccountingCommittedAndFlat'
assert not output.exists();output.write_text(json.dumps({'schema':'IFM.SP12.IndependentFundingDiff.v1','status':'DataOnlyNotFinanciallyQualified','fourSnapshotClosedDiffPassed':True,'unapprovedNumericChanges':0,'sourceRecordsUnchanged':64,'originalOracleSha256':original_sha,'startingCash':100000,'minimumFunding':51001,'expectedNetPnl':398,'expectedEndingCash':100398,'causalGatesDeclaredNotExecuted':5,'financialProfileAdmitted':False},indent=2));print(output)

