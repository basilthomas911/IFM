"""File-only qualification preset: add a pinned prepared-history fixture to the passed Morning Bull case."""
import argparse
import hashlib
import json
from pathlib import Path

def reference(path):
    path=Path(path).resolve()
    with path.open('rb') as stream:sha=hashlib.file_digest(stream,'sha256').hexdigest()
    return dict(Path=str(path),Bytes=path.stat().st_size,Sha256=sha)

def prepare(original_case,fixture_descriptor,output):
    original=json.loads(Path(original_case).read_text(encoding='utf-8-sig'))
    descriptor=json.loads(Path(fixture_descriptor).read_text(encoding='utf-8-sig'))
    if output.exists():raise FileExistsError('New immutable case directory required')
    for name in ['Source','Preset']:
        expected=original[name];actual=reference(expected['Path'])
        if any(actual[k]!=expected[k] for k in ['Bytes','Sha256']):raise ValueError('Original frozen case changed')
    actual=reference(descriptor['Path'])
    if any(actual[k]!=descriptor[k] for k in ['Bytes','Sha256']):raise ValueError('Prepared fixture changed')
    fixture=json.loads(Path(actual['Path']).read_text())
    preset=json.loads(Path(original['Preset']['Path']).read_text())
    if preset.get('QualificationCase')!='MorningBullProfit.SingleActor.v1' or preset.get('PreparedHistoryFixture') is not None:
        raise ValueError('Original single-actor profit case required')
    if fixture['Version']!=1 or fixture['Key']!=descriptor['Key'] or fixture['ValueDate']!=original['StartDate'] or fixture['HistoricalManifestSha256']!=preset['HistoricalManifest']['Sha256']:
        raise ValueError('Fixture belongs to another historical preparation')
    preset['PreparedHistoryFixture']=actual
    output.mkdir(parents=True)
    source=output/'SYNTHETIC-morning-bull-profit-source.json';source.write_bytes(Path(original['Source']['Path']).read_bytes())
    settings=output/'single-actor-morning-bull-profit-history-reuse-preset.json';settings.write_text(json.dumps(preset,indent=2)+'\n')
    source_ref,preset_ref=reference(source),reference(settings)
    inputs=[dict(Choice=dict(Name='SYNTHETIC Morning Bull profit — verified reusable history, fresh trading state',
        SourceManifestSha256=source_ref['Sha256'],StrategyPresetSha256=preset_ref['Sha256'],FirstDate=original['StartDate'],LastDate=original['EndDateInclusive']),
        SourceManifestPath=source_ref['Path'],StrategyPresetPath=preset_ref['Path'])]
    (output/'inputs.json').write_text(json.dumps(inputs,indent=2)+'\n')
    receipt=dict(Version=1,QualificationCase=preset['QualificationCase'],Source=source_ref,Preset=preset_ref,
        OriginalCase=reference(original_case),PreparedHistoryFixture=actual,Inputs=reference(output/'inputs.json'),
        StartDate=original['StartDate'],EndDateInclusive=original['EndDateInclusive'],EconomicSettingsChanged=False,
        StrategyRulesChanged=False,OrdersCreated=False,DatabaseWrites=False)
    (output/'prepared-case.json').write_text(json.dumps(receipt,indent=2)+'\n');return receipt

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--original-case',required=True,type=Path);parser.add_argument('--fixture',required=True,type=Path);parser.add_argument('--output',required=True,type=Path)
    args=parser.parse_args();print(json.dumps(prepare(args.original_case,args.fixture,args.output),indent=2))
