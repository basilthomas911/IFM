"""Offline native mapping review. No database, process start or trading."""
import argparse, base64, hashlib, json, re, struct, uuid
from datetime import datetime, timezone
from pathlib import Path

def sha(path):
    result = hashlib.sha256()
    with path.open('rb') as stream:
        while chunk := stream.read(1048576): result.update(chunk)
    return result.hexdigest()

def instant_ns(text):
    match = re.fullmatch(r'(.*T\d\d:\d\d:\d\d)(?:\.(\d{1,9}))?(Z|[+-]\d\d:\d\d)', text)
    if not match: raise ValueError('Exact dated instant required')
    value = datetime.fromisoformat(match[1] + match[3].replace('Z', '+00:00')).astimezone(timezone.utc)
    delta = value - datetime(1970, 1, 1, tzinfo=timezone.utc)
    return (delta.days * 86400 + delta.seconds) * 1000000000 + int((match[2] or '').ljust(9, '0'))

def decode_publication(value):
    """NativeLivePublication.ManagedAbi656.v1, sequential LiveMarketEvent128 + four u32 + 64 i64."""
    raw = base64.b64decode(value['Base64'], validate=True)
    if len(raw) != 656 or value['Encoding'] != 'NativeLivePublication.ManagedAbi656.v1' or hashlib.sha256(raw).hexdigest() != value['Sha256']:
        raise ValueError('OriginalPublicationBytes')
    source_size, lane, kind, instrument = struct.unpack_from('<4I', raw)
    size, flags, update, reserved = struct.unpack_from('<4I', raw, 128)
    if source_size != 128 or size != 656 or reserved != 0: raise ValueError('ExactPublicationLayout')
    fields = struct.unpack_from('<64q', raw, 144)
    has_market = bool(flags & 1)
    has_trade = has_market and bool(flags & 4)
    expected = dict(Kind=kind, NativeTradeOrdinal=fields[24] if has_trade else None,
                    NativeTradeStreamEpoch=str(uuid.UUID(bytes_le=raw[320:336])) if has_trade else None,
                    TradeProviderSequence=fields[14] if has_trade else None,
                    QuoteProviderSequence=fields[1] if has_market and flags & 2 else None)
    if any(value.get(key) != item for key, item in expected.items()): raise ValueError('PublicationMetadataMustMatchAbiBytes')
    return dict(**expected, Update=update, Fields=fields, Lane=lane, Instrument=instrument,
                Publisher=struct.unpack_from('<Q', raw, 64)[0] & 65535,
                Generation=str(uuid.UUID(bytes_le=raw[16:32])))

def checkpoint_kind(frame, publications):
    if frame['Presence'] & 2:
        if not any(v['Kind'] == 2 and v['NativeTradeOrdinal'] is not None and decode_publication(v)['Update'] == 3 for v in publications):
            raise ValueError('TradeCheckpointHasActualPublishedTrade')
        return 'TradeWithQuote' if frame['Presence'] & 1 else 'TradeOnly'
    if not (frame['Presence'] == 1 and frame['TradeSize'] == 0 and all(v['Kind'] == 1 for v in publications)
            and any(decode_publication(v)['Update'] == 1 and decode_publication(v)['Fields'][5]
                    and decode_publication(v)['Fields'][9] for v in publications)):
        raise ValueError('QuoteCheckpointHasActualQuoteAndNoNewTrade')
    return 'QuoteOnly'

def review(root, output):
    root, output = root.resolve(), output.resolve()
    if output.exists(): raise ValueError('Fresh append-only report required')
    checks, originals = [], []
    def require(value, name):
        if not value: raise ValueError(name)
        checks.append(name)
    def read(path):
        require(path.stat().st_size <= 67108864, 'BoundedJson:' + path.name)
        originals.append(dict(Path=str(path), Bytes=path.stat().st_size, Sha256=sha(path)))
        return json.loads(path.read_text(encoding='utf-8-sig'))
    def verify(pin):
        path = Path(pin['Path'])
        require(path.is_absolute() and path.stat().st_size == pin['Bytes'] and sha(path) == pin['Sha256'], 'ExactPin:' + path.name)
    terminal = read(root / 'root-native-invocation.json')
    require(terminal['ControllerExitCode'] == 0 and terminal['ControllerJoined'] and terminal['ConsoleJoined'] and terminal['PrimaryFailure'] is None and terminal['ConsoleFailure'] is None and not terminal['CleanupFailures'] and not terminal['UncertainResourcesRetained'], 'ActualControllerAndCleanupPassed')
    recipe_path = Path(terminal['Recipe'])
    require(sha(recipe_path) == terminal['RecipeSha256'], 'ExactOriginalRecipe')
    recipe = read(recipe_path)
    for key in ('Invocation', 'Executable', 'Wrapper', 'ConsoleHelper'): verify(recipe[key])
    admission_path = Path(terminal['Admission'])
    require(sha(admission_path) == terminal['AdmissionSha256'], 'ExactOriginalAdmission')
    admission = read(admission_path)
    require(admission['RootAdmitted'] and admission['MappingComponentQualified'] and admission['Profile'] == 'NativeMappingOnly' and not admission['FinancialExecutionPermitted'], 'NonfinancialAdmission')
    packet = read(Path(recipe['Invocation']['Path']))
    require(admission['Schema'] == 'IFM.SP16.NativeMappingAdmission.v2' and
            admission['NativeHistoryInitialization'] == packet['NativeHistoryInitialization'] == 'EmptyNativeHistoryForMapping.v1', 'ExplicitEmptyMappingHistoryModel')
    require(0 < len(packet['Pins']) <= 4096 and sum(p['Bytes'] for p in packet['Pins']) <= 1073741824, 'FinitePinnedClosure')
    for pin in packet['Pins'] + [packet['PhysicalProfile']]: verify(pin)
    result = read(Path(recipe['Output']))
    require(result['Passed'] and result['SourceTaskJoined'] and result['FailureCategory'] is None and result['CleanupFailure'] is None, 'ActualSourceCompletedAndJoined')
    require(result['RequestSha256'] == recipe['Invocation']['Sha256'] and not result['StrategyEvaluated'] and not result['FinancialLifecycleExecuted'] and not result['FullFeedIntegrationQualified'], 'ExactInvocationAndLimitedScope')
    request, actual = packet['Request'], result['Result']
    init = actual['Initialization']
    require(init['DeclaredMode'] == packet['NativeHistoryInitialization'] and init['HistoricalInputCount'] == 0
            and init['NativeEpoch'] == request['NativeEpoch'] and init['Instrument'] == request['Source']['Instrument']
            and init['NativePublicationPhaseReceipt'] == 'ActualNativeCompleteWarmupRpcAcknowledged'
            and init['IndicatorAndPreparationReadiness'] == 'NotQualified.NoIndicatorOrPreparationModel'
            and init['FinancialReadiness'] == 'NotQualified.NoFinancialAuthority', 'ActualProtocolPhaseWithoutHistoryReadinessClaim')
    require(actual['NativeEpoch'] == request['NativeEpoch'] and actual['ExecutableSha256'] == request['Executable']['Sha256'], 'NativeEpochAndImage')
    require(len(result['ActualNativeProcesses']) == 1 and actual['ActualNativeProcess'] == result['ActualNativeProcesses'][0], 'OriginalNativeIdentity')
    native = actual['ActualNativeProcess']
    require(Path(native['ExecutablePath']).resolve() == Path(request['Executable']['Path']).resolve()
            and sha(Path(native['ExecutablePath'])) == request['Executable']['Sha256'], 'ObservedNativePathMatchesHeldPinnedImage')
    require(len(terminal['ConsoleEvidence']) == 2, 'BothConsoleStreams')
    for evidence, name in zip(terminal['ConsoleEvidence'], ('controller.stdout.bin', 'controller.stderr.bin')):
        path = root / name
        require(evidence['EofObserved'] and not evidence['Overflow'] and evidence['FailureCategory'] is None and evidence['TotalBytes'] == evidence['CapturedBytes'] == path.stat().st_size and evidence['FullStreamSha256'] == sha(path), 'CompleteConsole:' + name)
    require(sum(x['CapturedBytes'] for x in terminal['ConsoleEvidence']) <= 1048576, 'SharedConsoleCap')
    rows = actual['Acknowledgments']; previous_raw = previous_time = 0; checkpoints = []
    require(0 < len(rows) <= request['Source']['MaximumFrames'], 'FiniteOriginalAcknowledgments')
    require(len(rows) == actual['Archive']['PrefixFrames'] + actual['Archive']['BusinessFrames']
            == len(actual['Driver']['Frames']) == actual['Driver']['LastAcknowledgedNativeSequence'], 'WholeOriginalArchivePrefixAcknowledged')
    for index, row in enumerate(rows, 1):
        raw = row['OriginalAppliedPublicFieldsJson'].encode('utf-8'); frame = json.loads(raw)
        require(hashlib.sha256(raw).hexdigest() == row['OriginalAppliedPublicFieldsSha256'], 'OriginalAppliedFields')
        require(row['AssignedNativeSequence'] == index == frame['Sequence'] and row['OriginalRawOrdinal'] == frame['Ordinal'] > previous_raw and row['OriginalProviderSequence'] == frame['ProviderSequence'], 'DistinctRawApplyProviderCoordinates')
        require(frame['AvailableNs'] >= previous_time and frame['Instrument'] == request['Source']['Instrument'] and frame['Publisher'] == request['Source']['Publisher'] and frame['Source'] == request['Source']['Source'], 'OriginalSourceOrder')
        cut = row['ReadCutFrozenDuringOriginalFrame']
        require(instant_ns(cut['AtUtc']) == ((frame['AvailableNs'] + 99) // 100) * 100 and cut['ValueDate'] == request['Source']['ValueDate'], 'OriginalFrameKnowledgeCut')
        require(len(row['ApplyPublications']) <= 2 and len(cut['Values']) <= 1, 'BoundedCopiedOutputs')
        for value in row['ApplyPublications'] + cut['Values']:
            decode_publication(value)
            require(True, 'OriginalPublicationBytesAndDecodedCoordinates')
            if value['NativeTradeOrdinal'] is not None: require(value['NativeTradeOrdinal'] > 0 and value['NativeTradeStreamEpoch'] == request['NativeEpoch'], 'NativeTradeCoordinate')
        for value in row['ApplyPublications']:
            decoded = decode_publication(value); fields = decoded['Fields']
            require(decoded['Lane'] == 1 and decoded['Instrument'] == frame['Instrument']
                    and decoded['Publisher'] == frame['Publisher'] and decoded['Generation'] == request['NativeEpoch'], 'AppliedPublicationOwner')
            if decoded['Kind'] == 1:
                require(fields[1] == frame['ProviderSequence'] and fields[2] == frame['EventNs'] // 100
                        and fields[3] == frame['ReceiveNs'] // 100 and fields[7] == frame['BidSize']
                        and fields[8] == frame['BidCount'] and fields[11] == frame['AskSize']
                        and fields[12] == frame['AskCount'] and (not fields[5] or fields[6] == frame['Bid'])
                        and (not fields[9] or fields[10] == frame['Ask']), 'AppliedQuoteMatchesThatRawFrame')
            if decoded['Kind'] == 2 and decoded['NativeTradeOrdinal'] is not None and decoded['Update'] == 3:
                require(fields[14] == frame['ProviderSequence']
                        and fields[15] == frame['EventNs'] // 100 and fields[16] == frame['ReceiveNs'] // 100
                        and fields[17] == frame['Price'] and fields[18] == frame['TradeSize'], 'AppliedTradeMatchesThatRawFrame')
        if row['OriginalRawOrdinal'] in recipe['RequiredRawCheckpoints']:
            kind = checkpoint_kind(frame, row['ApplyPublications'])
            require(True, 'ActualCheckpointKind:' + kind)
            checkpoints.append(dict(RawOrdinal=row['OriginalRawOrdinal'], ApplySequence=row['AssignedNativeSequence'],
                                    InputKind=kind,
                                    NewPublishedTrades=[dict(Ordinal=v['NativeTradeOrdinal'], Epoch=v['NativeTradeStreamEpoch']) for v in row['ApplyPublications']
                                                        if v['Kind'] == 2 and decode_publication(v)['Update'] == 3],
                                    ReadCutTradeState=[dict(Ordinal=v['NativeTradeOrdinal'], Epoch=v['NativeTradeStreamEpoch'])
                                                       for v in cut['Values'] if v['NativeTradeOrdinal'] is not None]))
        previous_raw, previous_time = frame['Ordinal'], frame['AvailableNs']
    require([c['RawOrdinal'] for c in checkpoints] == recipe['RequiredRawCheckpoints'], 'DeclaredCheckpoints')
    stop = read(root / 'root-final-stop-verification.json')
    require(stop['ControllerAbsent'] and stop['NativeProcessesAbsent'] and stop['Controller'] == terminal['Controller']
            and stop['NativeProcesses'] == result['ActualNativeProcesses'], 'RootObservedExactProcessAbsence')
    report = dict(Schema='IFM.SP16.NativeMappingOfflineReview.v3', Accepted=True, ChecksPassed=len(checks), PinnedFilesVerified=len(packet['Pins']), InputsAcknowledged=len(rows), Checkpoints=checkpoints, Originals=originals, Scope='Native mapping only; no journal, strategy, financial or full-feed acceptance.')
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open('x', encoding='utf-8') as stream: json.dump(report, stream, indent=2)
    return report

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__); parser.add_argument('root', type=Path); parser.add_argument('output', type=Path); args = parser.parse_args()
    report = review(args.root, args.output)
    print(json.dumps({k: v for k, v in report.items() if k != 'Originals'}, indent=2))
