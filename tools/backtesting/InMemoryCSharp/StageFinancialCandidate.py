"""Copy an existing immutable package into a new candidate and apply explicit module overlays.

No application or infrastructure is started. The normal C# package sealer/validator still
has to verify host resolution and the complete managed closure before any execution.
"""
import argparse
import hashlib
import json
import shutil
from pathlib import Path


def pin(path):
    digest = hashlib.sha256()
    with path.open('rb') as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            digest.update(chunk)
    return dict(Path=str(path.resolve()), Bytes=path.stat().st_size, Sha256=digest.hexdigest())


def stage(original_manifest, destination, overlays):
    original_manifest = Path(original_manifest).resolve(strict=True)
    destination = Path(destination).resolve()
    if destination.exists():
        raise FileExistsError('A new candidate directory is required')
    manifest = json.loads(original_manifest.read_text(encoding='utf-8-sig'))
    source = original_manifest.parent
    replacements = {}
    for item in overlays:
        value = Path(item).resolve(strict=True)
        if value.suffix.lower() != '.dll' or value.name.casefold() in {name.casefold() for name in replacements}:
            raise ValueError('Explicit unique DLL overlays required')
        replacements[value.name] = value
    overlay_pins = {name: pin(value) for name, value in replacements.items()}
    # Verify all source pins before materializing any candidate files.
    for expected in manifest['Files']:
        path = Path(expected['Path']).resolve(strict=True)
        path.relative_to(source)
        if pin(path) != expected:
            raise ValueError('Source package changed: ' + str(path))
    destination.mkdir(parents=True)
    sources = []
    for expected in manifest['Files']:
        path = Path(expected['Path'])
        target = destination / path.relative_to(source)
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(path, target)
        observed = pin(target)
        if (observed['Bytes'], observed['Sha256']) != (expected['Bytes'], expected['Sha256']):
            raise ValueError('Source copy does not match original pin: ' + str(path))
        sources.append(expected)
    for name, path in replacements.items():
        shutil.copyfile(path, destination / name)
        observed = pin(destination / name)
        if observed['Sha256'] != overlay_pins[name]['Sha256'] or pin(path) != overlay_pins[name]:
            raise ValueError('Overlay changed while staging: ' + name)
        symbols = path.with_suffix('.pdb')
        if symbols.exists():
            shutil.copyfile(symbols, destination / symbols.name)
        elif (destination / Path(name).with_suffix('.pdb')).exists():
            # Do not attach an old source map to new module bytes.
            (destination / Path(name).with_suffix('.pdb')).unlink()
    selection = {name: str(destination / Path(path).relative_to(source))
                 for name, path in manifest['AssemblySelection'].items()}
    additions = {}
    for name in replacements:
        assembly = Path(name).stem
        if assembly not in selection:
            additions[assembly] = '1.0.0.0'
            selection[assembly] = str(destination / name)
    # These small harness modules use the same existing runtime dependencies. Make
    # added assemblies explicit host assets rather than relying on ambient probing.
    for deps in destination.glob('*.deps.json'):
        data = json.loads(deps.read_text(encoding='utf-8-sig'))
        for target in data['targets'].values():
            entry = next((value for key, value in target.items()
                          if key.split('/')[0] == Path(deps.name.removesuffix('.deps.json')).name), None)
            if entry is None:
                continue
            for name, version in additions.items():
                entry.setdefault('dependencies', {})[name] = version
                target[name + '/' + version] = {'runtime': {name + '.dll': {}}}
                data['libraries'][name + '/' + version] = {'type': 'reference', 'serviceable': False, 'sha512': ''}
        deps.write_text(json.dumps(data, indent=2) + '\n', encoding='utf-8')
    result = {**manifest, 'AssemblySelection': selection,
              'Files': [pin(path) for path in sorted(destination.rglob('*')) if path.is_file()],
              'EntryAssembly': pin(destination / Path(manifest['EntryAssembly']['Path']).relative_to(source))}
    # BootstrapReady must come from the existing C# sealer, never this copier.
    if manifest['Qualification'] == 'BootstrapReady':
        result['Qualification'] = 'Unqualified'
        name = 'candidate-unsealed-template.json'
    else:
        name = original_manifest.name
    (destination / name).write_text(json.dumps(result, indent=2) + '\n', encoding='utf-8')
    receipt = dict(Schema='IFM.InMemoryCSharp.PackageStaging.v1', OriginalManifest=pin(original_manifest),
                   Candidate=str(destination), Overlays=list(overlay_pins.values()),
                   NewManagedAssets=additions, MetadataOnly=True, HostClosureVerified=False,
                   LifecycleQualified=False, DevelopmentStarted=False,
                   OriginalFileCount=len(sources), CandidateFileCount=len(result['Files']))
    # Keep build provenance outside the runtime closure being sealed.
    (destination.parent / (destination.name + '-staging-receipt.json')).write_text(
        json.dumps(receipt, indent=2) + '\n', encoding='utf-8')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--source-manifest', required=True)
    parser.add_argument('--new-directory', required=True)
    parser.add_argument('--overlay', action='append', default=[])
    args = parser.parse_args()
    stage(args.source_manifest, args.new_directory, args.overlay)
