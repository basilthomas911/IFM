"""Snapshot verified history inputs into bounded portable ZIP shards; never calculate features or launch IFM."""
import argparse
import hashlib
import json
import pathlib
import zipfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--manifest', required=True, type=pathlib.Path)
parser.add_argument('--output', required=True, type=pathlib.Path)
args = parser.parse_args()
root = args.output.resolve()
if root.exists():
    raise ValueError('Refusing to overwrite an existing snapshot')
original = args.manifest.read_bytes()
manifest = json.loads(original)
inputs = {}
for row in manifest['Entries']:
    for kind in ('Trades', 'Warmup', 'OriginalProof'):
        digest = row[kind + 'Sha256'].lower()
        path = pathlib.Path(row[kind + 'Path'])
        key = (digest, kind)
        if key in inputs and inputs[key] != path:
            raise ValueError('Ambiguous source identity')
        inputs[key] = path
root.mkdir(parents=True)
(root / 'original-manifest.json').write_bytes(original)

def descriptor(path, role, schema):
    digest = hashlib.file_digest(path.open('rb'), 'sha256').hexdigest()
    return dict(role=role, schemaId=schema, schemaVersion=1, bytes=path.stat().st_size,
                sha256=digest, contentId='sha256:' + digest)

ordered = sorted(inputs.items())
bundles, entries = [], []
for shard in range(8):
    part = ordered[shard::8]
    path = root / ('inputs-%02d.zip' % shard)
    rows = []
    with zipfile.ZipFile(path, 'x', compression=zipfile.ZIP_DEFLATED, compresslevel=3, allowZip64=True) as archive:
        for (expected, kind), source in part:
            info = zipfile.ZipInfo(expected, date_time=(2020, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o100444 << 16
            info._compresslevel = 3
            digest, count = hashlib.sha256(), 0
            with source.open('rb') as reader, archive.open(info, 'w', force_zip64=True) as writer:
                while block := reader.read(1024 * 1024):
                    digest.update(block)
                    count += len(block)
                    if count > 128 * 1024 * 1024:
                        raise ValueError('History entry exceeds explicit 128 MiB bound')
                    writer.write(block)
            if digest.hexdigest() != expected:
                raise ValueError('Pinned history input changed: ' + str(source))
            rows.append(dict(sha256=expected, bytes=count, archiveEntry=expected, kind=kind))
    bundle = descriptor(path, 'prepared-history-inputs-%02d' % shard, 'Zip.PreparedHistoryInputs.v1')
    if bundle['bytes'] > 256 * 1024 * 1024:
        raise ValueError('Compressed shard exceeds explicit 256 MiB bound')
    bundles.append(bundle)
    for row in rows:
        row['bundleSha256'] = bundle['sha256']
        entries.append(row)
    print(json.dumps(dict(Shard=shard, Entries=len(rows), Bytes=bundle['bytes'])), flush=True)
binding = dict(schemaVersion=1,
    originalManifest=descriptor(root / 'original-manifest.json', 'original-history-manifest', 'Json.EsDailyArchiveManifest.v1'),
    bundles=bundles, entries=sorted(entries, key=lambda x: (x['sha256'], x['kind'])),
    totalExpandedBytes=sum(row['bytes'] for row in entries), maximumEntryBytes=max(row['bytes'] for row in entries))
(root / 'history-bindings.json').write_text(json.dumps(binding, indent=2) + '\n', encoding='utf-8')
print(json.dumps(dict(Entries=len(entries), CompressedBytes=sum(x['bytes'] for x in bundles),
                     ExpandedBytes=binding['totalExpandedBytes'], FeaturesRecalculated=0)), flush=True)
