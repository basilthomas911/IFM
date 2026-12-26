"""Author a portable Morning Bull package from pinned W01 inputs and an independent oracle. Never runs IFM."""
import hashlib
import json
import pathlib
import shutil
import argparse

ROOT = pathlib.Path(__file__).resolve().parents[2]
OLD = ROOT / '.artifacts/blocker-resolution/prepared-data/morning-bull-daily-futures-v2-case-v13'
SHAPES = ROOT / 'TomasAI.IFM.Application.Backtesting.CaseContracts.UnitTests/Fixtures'
arguments = argparse.ArgumentParser(description=__doc__)
arguments.add_argument('--output', type=pathlib.Path, default=ROOT / '.artifacts/w02-contracts/morning-bull-profit-v3')
arguments.add_argument('--history-snapshot', type=pathlib.Path, default=ROOT / '.artifacts/w02-contracts/history-input-snapshot-v1')
args = arguments.parse_args()
PACKAGE = args.output.resolve()
STORE = ROOT / '.artifacts/w02-contracts/content'
HANDOFF = ROOT / 'Documents/system/backtesting-inventories/2026-12-17/w01-w02'
CASE_ID = 'morning-bull-profit-daily-futures-v1'

def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))

def shape(name):
    return read(SHAPES / (name + '.v1.json'))

def sha(path):
    digest = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(4 * 1024 * 1024), b''):
            digest.update(block)
    return digest.hexdigest()

def descriptor(path, role, schema, external=False):
    digest = sha(path)
    result = dict(role=role, schemaId=schema, schemaVersion=int(schema.rsplit('.v',1)[1]), bytes=path.stat().st_size, sha256=digest)
    if external:
        target = STORE / digest
        if target.exists():
            if sha(target) != digest:
                raise ValueError('Existing content store collision')
        else:
            shutil.copyfile(path, target)
        result['contentId'] = 'sha256:' + digest
    else:
        result['path'] = path.relative_to(PACKAGE).as_posix()
    return result

def emit(name, schema, value, role=None):
    path = PACKAGE / (name + '.json')
    path.write_text(json.dumps(value, indent=2) + '\n', encoding='utf-8')
    return descriptor(path, role or name, schema)

def money(amount, role):
    return dict(amount=str(amount), currency='USD', financialRole=role)

def typed(kind, value, unit, **kwargs):
    return dict(type=kind, value=value, unit=unit, **kwargs)

if PACKAGE.exists():
    raise ValueError('Refusing to overwrite an existing package: ' + str(PACKAGE))
PACKAGE.mkdir(parents=True)
STORE.mkdir(parents=True, exist_ok=True)
old_case = read(OLD / 'case.json')
old_preset = read(OLD / 'preset.json')
old_source = read(OLD / 'source.json')
runtime = read(ROOT / '.artifacts/blocker-resolution/evidence/daily-startup-qualified-v17/runtime-capability-admission.json')
start, end = old_case['StartUtc'], old_case['ExclusiveEndUtc']
configured = shape('ReferenceManifest')['configuration']
configured.update(workloadProfile='DailyFutures.v1', optionsExcluded=True, parameterRuntimeEnabled=True,
    fmpScheduleEnabled=False, historicalWarmupEnabled=True, rawFuturesStorageEnabled=True,
    marketDataRecoveryEnabled=True, intrinsicTimeWorkflowEnabled=True, esDailyOnly=True, localDecisionRuntimeEnabled=False)

# Actual binary identities, not a claim that this is the complete W13 deployment package.
reference = shape('ReferenceManifest')
reference.update(referenceId='DR1.DailyFutures.DependencyOverlay.20261217.v1',
    sourceIdentity=dict(revision=read(HANDOFF / 'reference-baseline.json')['Candidate']['BaseCommit'],
        modifications=descriptor(HANDOFF / 'source-inventory.json','source-modifications','Json.W01IdentityInventory.v1',True),
        acceptanceScope='W01CompatibilityOnly'),
    enabledComponents=[item['Id'] for item in old_case['Components']], configuration=configured,
    runtimeVersions=[dict(role='dotnet-runtime',version='11.0.1'),dict(role='source-ordering',version='ReplayOrdering.v1'),
                     dict(role='portable-contract-schema',version='1')])
binary_paths = [pathlib.Path(item['Path']) for item in read(ROOT / '.artifacts/blocker-resolution/evidence/clockfix-daily-history-feature-binaries-before-v1.json')['Files']]
binary_paths += [pathlib.Path(old_source[name]['Path']) for name in ['NativeLibrary','ReplayExecutable']]
binary_paths += [ROOT / 'TomasAI.IFM.Application.Backtesting.RunHost/bin/Debug/net11.0' / (name + '.dll')
                 for name in ['TomasAI.IFM.Application.Backtesting','TomasAI.IFM.Application.Backtesting.Worker',
                              'TomasAI.IFM.Application.Backtesting.RunHost','TomasAI.IFM.Domain.Reference']]
reference['artifacts'] = [descriptor(path,'reference-'+path.stem, 'Binary.Exe.v1' if path.suffix=='.exe' else 'Binary.Dll.v1',True) for path in binary_paths]
reference_ref = emit('reference', 'ReferenceManifest.v1', reference)

publications = [descriptor(OLD / 'generic-parameter-import.messagepack','normal-parameter-publications','MessagePack.ParameterImport.v1',True)]
publication_source_artifacts = []
for field, schema in [('RegimeProfiles','MessagePack.RegimeProfiles.v1'),('AssessmentProfiles','MessagePack.AssessmentProfiles.v1')]:
    if old_preset.get(field):
        publication_source_artifacts.append(descriptor(pathlib.Path(old_preset[field]['Path']),field.lower(),schema,True))
configured['parameterPublications'] = publications
reference['configuration'] = configured
reference_ref = emit('reference', 'ReferenceManifest.v1', reference)
baseline = shape('ConfigurationBaseline')
baseline.update(referenceSha256=reference_ref['sha256'], variantId='DailyFutures.MorningBull.ApprovedPolicy.v1', configuration=dict(configured))
baseline['configuration']['parameterPublications'] = publications
baseline_ref = emit('configuration', 'ConfigurationBaseline.v1', baseline)

registry = shape('CapabilityRegistry')
registry.update(referenceSha256=reference_ref['sha256'], registryVersion='W02a.DailyFutures.Provisional.v1')
actual = {item['Id']:item for item in runtime['ActualAdapters']}
registry['components'] = [dict(id=item['Id'],status='Pending',
    activationPredicate='ExplicitDailyFuturesWorkload',binarySha256=actual[item['Id']]['Sha256'],
    requiredDependencies=item['Dependencies'],optionalDependencies=[],apiContracts=item['RequiredApiSignatures'],
    sourceRoles=item['SourceIds'],timerOwners=item['LogicalTimerOwners'],
    preparationOwner=item['Id'],readinessPredicate='NormalReadinessRequired_W02bBindingPending',
    producerContracts=[],consumerContracts=[],configurationSelectors=['DailyFutures.v1'],subscriptions=[])
    for item in old_case['Components']]
registry_ref = emit('capabilities', 'CapabilityRegistry.v1', registry)

def provenance(role, artifact):
    return dict(classification='SyntheticControlled', sourceId=role, originals=[artifact], transformations=[],
                limitations=['Controlled fixture input; not a historical-return or captured-latency claim.'])

sources = shape('SourcesManifest'); sources['sources'] = []
source_refs = []
for item in old_case['Sources']:
    path = OLD / item['RelativePath']
    if not path.is_file() or sha(path) != item['Sha256'] or path.stat().st_size != item['Bytes']:
        raise ValueError('Pinned W01 source changed: ' + item['Id'])
    if item['Kind'] == 'Definitions':
        codec = 'DBN.InstrumentDef.v3' if path.suffix=='.zst' else 'Jsonl.DbnDefinitions.v1'
    elif item['Kind'] == 'MarketEvents':
        codec = 'DBN.Mbp10.v3'
    elif item['Kind'] == 'SeedBars':
        codec = 'DBN.Ohlcv1s.v3' if 'second' in item['Id'] else 'DBN.Ohlcv1m.v3'
    elif item['Kind'] == 'EconomicCalendar': codec='Json.EconomicCalendar.v1'
    elif item['Kind'] == 'TreasuryCurves': codec='Json.TreasuryCurves.v1'
    elif item['Kind'] == 'HistoricalProviderRecords': codec='Json.HistoricalProviderRecords.v1'
    elif item['Kind'] == 'SessionCalendar': codec='Json.CmeCalendar.v1'
    else: raise ValueError('Unsupported source kind: '+item['Kind'])
    artifact=descriptor(path,item['Id'],codec,True);source_refs.append(artifact)
    availability = ('ControlledBarIntervalEnd.v1' if item['Kind'] in ['SeedBars','HistoricalProviderRecords']
                    else 'CapturedReceiveTime.v1' if item['Kind']=='MarketEvents' else 'ExplicitObservationAvailableAt.v1')
    sources['sources'].append(dict(id=item['Id'],role=item['Id'],format=codec,producerVersion=item['ProducerVersion'],
        artifact=artifact,contracts=(['ES20261218','VX20261118','VX20261216'] if item['Kind'] in ['EconomicCalendar','TreasuryCurves'] or '*' in item['Contracts'] else item['Contracts']),timeframes=[],
        coverage=dict(startUtc=item['CoverageStartUtc'],endExclusiveUtc=item['CoverageExclusiveEndUtc']),
        availableAtUtc=item['AvailableAtUtc'],availabilityModel=availability,provenance=provenance(item['Id'],artifact)))
for artifact in publication_source_artifacts:
    source_refs.append(artifact)
    sources['sources'].append(dict(id=artifact['role'],role=artifact['role'],format=artifact['schemaId'],
        producerVersion='PinnedOriginalTypedPublicationArchive.v1',artifact=artifact,contracts=['ES20261218'],timeframes=[],
        coverage=dict(startUtc=start,endExclusiveUtc=end),availableAtUtc=start,
        availabilityModel='ExplicitObservationAvailableAt.v1',provenance=provenance(artifact['role'],artifact)))
exchange_calendar_ref=emit('exchange-calendar','Json.CmeCalendar.v1',dict(
    schemaVersion=1,calendarVersion='ES.Daily.ExchangeCalendar.v1',timezone='America/New_York',
    valueDate='2026-11-04',sessionStartUtc='2026-11-03T23:00:00Z',sessionEndUtc='2026-11-04T22:00:00Z',
    rthStartUtc='2026-11-04T14:30:00Z',rthEndUtc='2026-11-04T21:00:00Z',
    classification='SyntheticControlled',qualification='Declared case-session facts; normal calendar semantic binding remains W02b'))
source_refs.append(exchange_calendar_ref)
sources['sources'].append(dict(id='exchange-calendar',role='exchange-calendar',format='Json.CmeCalendar.v1',
    producerVersion='NormalCalendarCaseFacts.v1',artifact=exchange_calendar_ref,contracts=['ES20261218'],timeframes=[],
    coverage=dict(startUtc='2026-11-03T23:00:00Z',endExclusiveUtc='2026-11-04T22:00:00Z'),
    availableAtUtc='2026-11-03T23:00:00Z',availabilityModel='ExplicitObservationAvailableAt.v1',
    provenance=provenance('exchange-calendar',exchange_calendar_ref)))
sources_ref=emit('sources','SourcesManifest.v1',sources)

recipe_ref=emit('normal-financial-recipe','Json.NormalFinancialRecipe.v1',old_preset['FinancialRecipe'])
state=shape('StartingState');state.update(accountRole='emulator-account',portfolioRole='daily-portfolio',fundRole='morning-bull-fund',
    capital=money('50000','Capital'),configuredMarginPerContract=money('25000','ConfiguredEmulatorMargin'),
    fundingMultiplier=dict(value='2',unit='Multiplier'),allocatedFundingPerContract=money('50000','AllocatedFunding'),
    maximumContracts=1,riskLimit=money('1000','RiskLimit'),riskFraction=dict(value='0.02',unit='Fraction'),
    lossLimit=money(str(old_preset['FinancialRecipe']['Limits']['MaximumDrawdownUsd']),'LossLimit'),normalOwnerCommands=[recipe_ref])
state_ref=emit('starting-state','StartingState.v1',state)
execution=shape('ExecutionProfile');execution.update(executionModel=old_preset['FuturesCashPolicy'],modelVersion='1',
    commissionPerContractSide=money('1','Fee'),slippageTicks=old_preset['SlippageTicks'],
    brokerResponseLatency=dict(value=0,unit='Milliseconds'),maximumQuoteAge=dict(value=2000,unit='Milliseconds'),
    pointValue=money('50','PointValue'),tickSize=typed('Decimal','0.25','PricePoints',instrument='ES20261218'),
    quantity=typed('Integer',1,'Contracts',instrument='ES20261218'),policyPublications=publications)
execution_ref=emit('execution','ExecutionProfile.v1',execution)
metrics=shape('MetricsProfile');metrics.update(metrics=[
    dict(id='closed-trade-count',sourceRole='broker-fill-originals',unit='Count',aggregation='Count',missingEvidence='Fail'),
    dict(id='closed-net-pnl',sourceRole='financial-journal',unit='USD',currency='USD',financialRole='RealizedPnl',aggregation='Sum',missingEvidence='Fail')])
metrics['equity'].update(realizedLabel='QualifiedRealizedEquity',markedLabel='QualifiedMarkedEquity')
metrics_ref=emit('metrics','MetricsProfile.v1',metrics)
resource=shape('ResourceProfile');resource.update(profileId='DailyFutures.BoundedFirstCase.v1',totalAttemptPhysicalSeconds=1800,cleanupReservePhysicalSeconds=60,
    fixturePreparationBudget=dict(value=600,unit='Seconds'),metricsProfile=metrics_ref)
durations={'phaseTimeout':300,'ioTimeout':120,'noProgressTimeout':180,'cleanupTimeout':30,'joinTimeout':15}
for key,value in durations.items():resource['limits'][key]=dict(value=value,unit='Seconds')
resource['limits'].update(queueItems=10000,queueBytes=67108864,inFlight=64,processMemoryBytes=4294967296,
    databasePoolConnections=64,diskBytes=10737418240,originalRetentionBytes=5368709120,temporaryBytes=2147483648,
    freeSpaceReserveBytes=1073741824,pageItems=500,responseBytes=4194304,consoleLines=10000)
limit_schema=read(ROOT / 'tools/backtesting/schemas/v1/ResourceProfile.v1.schema.json')['properties']['limits']['properties']
if 'startupCausalReceiptLimit' in limit_schema:resource['limits'].update(startupCausalReceiptLimit=100000,defaultCausalReceiptLimit=10000)
resource['chart'].update(inFlight=1,databaseConnections=2,pagePoints=500,pollPhysicalMilliseconds=1000,
    maximumCharts=3,maximumSeries=12,pointsPerSeries=5000,totalPoints=60000,plotBytes=2097152,metadataBytes=262144)
resource_ref=emit('resources','ResourceProfile.v1',resource)

assertions=shape('Assertions');assertions.update(targetStrategy=old_case['Lifecycle']['StrategyPolicy'],
    normalExitCode=old_case['Lifecycle']['ExitReason'],allowedNoTradeRuleCodes=[])
assertions['intendedItiEvents']=[dict(kind='TrendDirectionChanged',role='Analysis',interval=dict(startUtc=start,endExclusiveUtc=end)),
                               dict(kind='Trending',role='Execution',interval=dict(startUtc='2026-11-04T14:33:00Z',endExclusiveUtc=end))]
def assertion(identifier, operator, role, field, expected):
    return dict(id=identifier,caseId=CASE_ID,role=role,scope=dict(strategy=assertions['targetStrategy'],contract='ES20261218',accountRole='emulator-account',horizon='Daily'),
        interval=dict(startUtc=start,endExclusiveUtc=end),operator=operator,actual=dict(sourceRole=role,field=field),
        expected=expected,sourceRoles=[role],comparator='Exact',failureExplanation=identifier+' did not match independently authored expectation',missingEvidence='Fail')
assertions['assertions']=[
    assertion('opening-fill-exactly-once','ExactlyOnce','broker-fill-originals','/opening',typed('Integer',1,'Count')),
    assertion('closing-fill-exactly-once','ExactlyOnce','broker-fill-originals','/closing',typed('Integer',1,'Count')),
    assertion('no-extra-positions','NoUnexpected','broker-fill-originals','/additionalPositions',typed('Integer',0,'Count')),
    assertion('final-open-quantity-zero','Equals','broker-fill-originals','/finalOpenQuantity',typed('Integer',0,'Contracts',instrument='ES20261218')),
    assertion('round-trip-fees','Equals','financial-journal','/attributedFeesUsd',typed('Decimal','2','USD',currency='USD',financialRole='Fee')),
    assertion('normal-exit','Equals','workflow-originals','/exitReason',typed('String',assertions['normalExitCode'],'Text')),
    assertion('gross-net-and-cash-exact','Reconciles','financial-journal','/closedTrade',typed('String','SourceLinkedFillsPointValueFeesAndCash.v1','Text')),
    assertion('fills-match-source-and-profile','LinkedTo','broker-fill-originals','/fills',typed('String','OriginalExecutableQuoteAndPinnedExecutionProfile.v1','Text')),
    assertion('no-duplicate-financial-posts','ExactlyOnce','financial-journal','/operationPostings',typed('Integer',1,'Count'))]
if 'evidenceRoles' in read(ROOT/'tools/backtesting/schemas/v1/Assertions.v1.schema.json')['properties']:
    assertions['evidenceRoles']=[dict(role=role,owner=owner,readModelSchema=schema,access='ReadOnly',status='Pending') for role,owner,schema in
        [('broker-fill-originals','NormalEmulatorOriginals','BrokerFillOriginals.v1'),('financial-journal','NormalFinancialLedger','FinancialJournal.v1'),('workflow-originals','NormalWorkflowObserver','WorkflowObservations.v1')]]
oracle_path=HANDOFF / 'morning-bull-input-oracle-v3.json'
independent_oracle=read(oracle_path)
if independent_oracle['Status'] != 'InputDerived_NormalReferenceBound' or independent_oracle['DescriptorCorrectionRequired']:
    raise ValueError('The independent normal-reference-bound oracle is required')
expected=independent_oracle['Expected']
if independent_oracle['MarketSha256'] != next(item['sha256'] for item in source_refs if item['role']=='es-events'):
    raise ValueError('Independent oracle belongs to another original market source')
oracle_ref=descriptor(oracle_path,'independent-lifecycle-input-oracle','Json.IndependentLifecycleOracle.v1',True)
pricing_ref=descriptor(HANDOFF / 'morning-bull-normal-pricing-proof-v1.json',
                       'normal-pricing-reference-proof','Json.NormalPricingReferenceProof.v1',True)
assertions['references']=[oracle_ref,pricing_ref]
for side in ['Opening','Closing']:
    lower=side.lower()
    assertions['assertions'] += [
        assertion(lower+'-fill-price','Equals','broker-fill-originals','/'+lower+'/price',
                  typed('Decimal',expected[side+'FillPrice'],'PricePoints',instrument=expected['Contract'])),
        assertion(lower+'-fill-logical-utc','Equals','broker-fill-originals','/'+lower+'/occurredAtUtc',
                  typed('Timestamp',expected[side+'FillLogicalUtc'],'UtcTimestamp')),
        assertion(lower+'-original-quote','LinkedTo','broker-fill-originals','/'+lower+'/quoteRecordSha256',
                  typed('String',expected[side+'Quote']['OriginalRecordSha256'],'Text'))]
for identifier,field,key,role in [('exact-gross-pnl','/attributedGrossPnlUsd','GrossPnlUsd','RealizedPnl'),
                                 ('exact-net-pnl','/attributedNetPnlUsd','NetPnlUsd','RealizedPnl'),
                                 ('exact-final-cash','/finalCashUsd','FinalCashUsd','Cash')]:
    assertions['assertions'].append(assertion(identifier,'Equals','financial-journal',field,
        typed('Decimal',expected[key],'USD',currency='USD',financialRole=role)))
assertions_ref=emit('assertions','Assertions.v1',assertions)
cache=read(ROOT/'.artifacts/blocker-resolution/evidence/clockfix-daily-history-equivalence-v1.json')
history=shape('ReusablePreparation');history.update(artifact=descriptor(pathlib.Path(cache['NewDescriptor']['Path']),'prepared-history','Legacy.EsDailyPreparedHistory.v1',True),
    causalCutoffUtc='2026-11-03T22:00:00Z',sourceSha256s=[item['sha256'] for item in source_refs],
    producerVersions=['ES.Daily.LocalArchiveFeatures.v1'],implementationSha256=cache['CurrentImplementation'])
history_ref=emit('preparation','ReusablePreparation.v1',history)

case=shape('ApplicationBacktestCase');case.update(caseId=CASE_ID,reference=reference_ref,capabilityRegistry=registry_ref,
    configurationBaseline=baseline_ref,sources=[sources_ref],startingState=state_ref,executionProfile=execution_ref,
    resourceProfile=resource_ref,assertions=assertions_ref,reusablePreparation=[history_ref],evidenceKind='SyntheticControlled')
case['featuresUnderTest'].update(features=[dict(id=item['Id'],enabled=True,requiredExercise=True) for item in old_case['Components']])
case['time'].update(calendar=exchange_calendar_ref,calendarVersion='ES.Daily.ExchangeCalendar.v1',
    timezone='America/New_York',firstExchangeDate='2026-11-04',lastExchangeDate='2026-11-04',
    preparationStartUtc='2026-11-03T23:00:00Z',admissionUtc=start,businessEndExclusiveUtc=end)
time_schema=read(ROOT/'tools/backtesting/schemas/v1/ApplicationBacktestCase.v1.schema.json')['properties']['time']['properties']
if 'indicatorSeedAsOfUtc' in time_schema:case['time'].update(indicatorSeedAsOfUtc='2026-11-04T14:25:00Z',indicatorSeedAvailabilityContract='ControlledBarIntervalEnd.v1')
case['provenance']=dict(classification='SyntheticControlled',sourceId='morning-bull-controlled-input-package',originals=source_refs,
    transformations=[],limitations=[
        'Offline W02b qualification is required; actual runtime ownership, startup, verifier/evidence readback and financial lifecycle remain later gates.',
        'No captured receive timestamps exist for OHLCV; controlled interval-end availability is explicit.',
        'Exact entry/exit, original quote identities, logical fill times and $398 net-profit assertions are independently input-derived; no observed run output was used.',
        'Normal first-case funding/risk/cost values retained. Configured margin is not an exchange/broker margin observation.',
        'All 399 raw history inputs are bound through authenticated immutable ZIP shards; offline qualification verifies closure without recalculation or old-path fallback.',
        'Only one session is selected; multi-session owner handoff is unsupported.',
        'No development, strategy playback or full financial lifecycle was started.'])

# A closed portable adapter graph preserves ordinary worker DTOs while replacing every
# operational input locator with a pinned content identity. Original history-manifest
# paths remain only inside its authenticated provenance bytes; the dedicated history
# adapter must resolve those entries through the bounded bundle map.
adapter_artifacts = {item['sha256']: item for item in source_refs + reference['artifacts'] + publications}
source_codecs = {item['sha256']: item['schemaId'] for item in source_refs}
named_codecs = dict(NativeLibrary='Binary.Dll.v1', ReplayExecutable='Binary.Exe.v1',
    EconomicCalendar='Json.EconomicCalendar.v1', AdditionalEconomicCalendars='Json.EconomicCalendar.v1',
    HistoricalManifest='Json.EsDailyArchiveManifest.v1', PreparedHistoryFixture='Legacy.EsDailyPreparedHistory.v1',
    ParameterImport='MessagePack.ParameterImport.v1', RegimeProfiles='MessagePack.RegimeProfiles.v1',
    AssessmentProfiles='MessagePack.AssessmentProfiles.v1', CapabilityProfile='Json.NormalCapabilityProfile.v1')

def pin_input(path, expected_hash, expected_bytes, role, codec):
    path = pathlib.Path(path)
    if path.stat().st_size != expected_bytes or sha(path) != expected_hash:
        raise ValueError('Pinned adapter input changed: ' + str(path))
    item = descriptor(path, role, codec, True)
    prior = adapter_artifacts.get(item['sha256'])
    if prior and prior['schemaId'] != item['schemaId']:
        raise ValueError('Conflicting artifact codec: ' + role)
    adapter_artifacts[item['sha256']] = prior or item
    return item

def portable_node(value, field='root'):
    if isinstance(value, list):
        return [portable_node(item, field) for item in value]
    if not isinstance(value, dict):
        return value
    result = {key: portable_node(item, key) for key, item in value.items()}
    if 'PreparedPath' in value:
        codec = 'Jsonl.DbnDefinitions.v1' if field == 'Definitions' else 'Jsonl.DbnOhlcv.v1'
        item = pin_input(value['PreparedPath'], value['PreparedSha256'], value['PreparedLength'],
                         'worker-prepared-' + value['PreparedSha256'][:16], codec)
        result.pop('PreparedPath')
        result['PreparedContentId'] = item['contentId']
    if 'Path' in value:
        codec = source_codecs.get(value.get('Sha256')) or named_codecs.get(field)
        if not codec:
            raise ValueError('No explicit worker codec for ' + field)
        item = pin_input(value['Path'], value['Sha256'], value['Bytes'],
                         'worker-input-' + value['Sha256'][:16], codec)
        result.pop('Path')
        result['ContentId'] = item['contentId']
    if 'PackageRoot' in result:
        result['PackageRoot'] = '@RUN_INPUTS'
    if 'RelativePath' in result:
        if result.get('Sha256') not in adapter_artifacts:
            raise ValueError('Unbound relative input: ' + result['RelativePath'])
        result['RelativePath'] = 'artifacts/' + result['Sha256']
    return result

dataset = portable_node(old_source)
preset = portable_node(old_preset)
preset['CaseData']['Id'] = CASE_ID
preset['PhysicalLifetime'] = '00:29:00'
adapter_payload_ref = emit('worker-adapter-payload','Json.ReplayWorkerAdapter.v1',
                          dict(Version=1,Dataset=dataset,Preset=preset,SourceMappings=[
    dict(SourceId='calendar',Target='/Dataset/ReferenceData/Calendar/Source',OwnerRole='market-application',ContractScope='ConsumerApplicability'),
    dict(SourceId='treasury',Target='/Dataset/ReferenceData/Treasury/Source',OwnerRole='market-application',ContractScope='ConsumerApplicability'),
    dict(SourceId='regimeprofiles',Target='/Preset/RegimeProfiles',OwnerRole='applied-parameter-generation',ContractScope='ProviderContractIdentity'),
    dict(SourceId='assessmentprofiles',Target='/Preset/AssessmentProfiles',OwnerRole='applied-parameter-generation',ContractScope='ProviderContractIdentity'),
    dict(SourceId='exchange-calendar',Target='@PortableCalendar',OwnerRole='market-host',ContractScope='ConsumerApplicability')]))
snapshot = args.history_snapshot.resolve()
history_bindings = read(snapshot / 'history-bindings.json')
original_manifest = history_bindings['originalManifest']
pin_input(snapshot / 'original-manifest.json', original_manifest['sha256'], original_manifest['bytes'],
          original_manifest['role'], original_manifest['schemaId'])
for index, item in enumerate(history_bindings['bundles']):
    pin_input(snapshot / ('inputs-%02d.zip' % index), item['sha256'], item['bytes'], item['role'], item['schemaId'])
history_bindings_ref = emit('history-bindings','Json.PreparedHistoryBindings.v1',history_bindings)
proofs = [descriptor(ROOT / '.artifacts/blocker-resolution/evidence/daily-startup-qualified-v17/runtime-capability-admission.json',
                     'qualified-runtime-admission','Json.W01RuntimeAdmission.v1',True),
          descriptor(pathlib.Path(old_preset['CapabilityProfile']['Path']),
                     'qualified-capability-profile','Json.W01CapabilityProfile.v1',True)]
# The compiled profile is the same bytes used by the worker. A content identity may
# have only one codec; use its normal codec for both worker input and qualification.
proofs[1]['schemaId'] = 'Json.NormalCapabilityProfile.v1'
for item in proofs:
    adapter_artifacts.setdefault(item['sha256'], item)
adapter_ref = emit('worker-adapter','ReplayWorkerAdapter.v1',dict(schemaVersion=1,
    artifacts=sorted(adapter_artifacts.values(),key=lambda item:item['sha256']),
    adapterPayload=adapter_payload_ref,historyBindings=history_bindings_ref))
case['workerAdapter'] = adapter_ref
history['sourceSha256s'] = [original_manifest['sha256'], history_bindings_ref['sha256']] + [item['sha256'] for item in history_bindings['bundles']]
case['reusablePreparation'] = [emit('preparation','ReusablePreparation.v1',history)]
emit('case','ApplicationBacktestCase.v1',case)
from DeriveMorningBullInputOracle import derive
rederived = derive(PACKAGE, ROOT, pricing_proof=HANDOFF / 'morning-bull-normal-pricing-proof-v1.json')
if rederived['EconomicInputProjectionSha256'] != independent_oracle['EconomicInputProjectionSha256'] or rederived['Expected'] != independent_oracle['Expected']:
    raise ValueError('Final package economic inputs differ from the frozen independent oracle')
print(json.dumps(dict(Package=str(PACKAGE),ContentStore=str(STORE),Sources=len(sources['sources']),
                      OracleEconomicInputSha256=rederived['EconomicInputProjectionSha256'],
                      CoverageValidated=False,TradingAuthorized=False)))
