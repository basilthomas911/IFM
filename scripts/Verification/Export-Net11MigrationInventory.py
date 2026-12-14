"""Read-only MSBuild evaluation for migration planning; never builds or restores projects."""
import argparse
import concurrent.futures
import hashlib
import json
from pathlib import Path
import re
import subprocess


def run(*args):
    return subprocess.run(args, capture_output=True, text=True, encoding='utf-8', errors='replace')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', required=True, type=Path)
    parser.add_argument('--workers', type=int, default=4)
    options = parser.parse_args()
    root = Path(__file__).resolve().parents[2]
    old_path = root / 'Documents/system/NET11-Migration-Inventory-2026-12-06.json'
    old = json.loads(old_path.read_text(encoding='utf-8'))
    candidates = {p['path'] for p in old['projects']}
    git = run('git', '-C', str(root), 'ls-files', '--cached', '--others', '--exclude-standard', '--', '*.csproj')
    if git.returncode:
        raise RuntimeError(git.stderr)
    candidates.update(p for p in git.stdout.splitlines() if not p.startswith(('TWS API/', '.'))
                      and '/obj/' not in p and '/bin/' not in p)
    solution = (root / 'TomasAI.IFM.sln').read_text(encoding='utf-8-sig')
    solution_paths = {p.replace('\\', '/') for p in re.findall(r'"([^"\r\n]+\.csproj)"', solution)}
    evaluations = []

    def evaluate(job):
        path, rid = job
        project = root / path
        result = run('dotnet', 'msbuild', str(project), '-nologo', '-p:Configuration=Release',
                     '-p:RuntimeIdentifier=' + rid,
                     '-getProperty:TargetFramework,TargetFrameworks,OutputType,IsTestProject,LangVersion,IsRoslynComponent,TargetPlatformIdentifier',
                     '-getItem:ProjectReference,PackageReference')
        item = dict(Path=path, RuntimeIdentifier=rid, InMainSolution=path in solution_paths,
                    SourceSha256=hashlib.sha256(project.read_bytes()).hexdigest() if project.exists() else None,
                    EvaluationExitCode=result.returncode)
        try:
            # Warnings may precede the JSON envelope for old SDK targets.
            text = result.stdout
            data = json.loads(text[text.index('{'):])
            item['Properties'] = data['Properties']
            item['ProjectReferences'] = [dict(Path=str(Path(p['FullPath']).resolve().relative_to(root)).replace('\\', '/'),
                                            OutputItemType=p.get('OutputItemType', ''), ReferenceOutputAssembly=p.get('ReferenceOutputAssembly', ''))
                                         for p in data.get('Items', {}).get('ProjectReference', [])]
            item['Packages'] = [dict(Name=p['Identity'], Version=p.get('Version'), VersionOverride=p.get('VersionOverride'))
                                for p in data.get('Items', {}).get('PackageReference', [])]
        except (ValueError, KeyError) as error:
            item['Error'] = str(error)
            item['Diagnostic'] = (result.stderr + result.stdout)[-4000:]
        return item

    jobs = [(path, rid) for path in sorted(candidates) for rid in ('win-x64', 'linux-x64')]
    with concurrent.futures.ThreadPoolExecutor(max_workers=max(1, options.workers)) as executor:
        for i, item in enumerate(executor.map(evaluate, jobs), 1):
            evaluations.append(item)
            if i % 50 == 0:
                print(f'Evaluated {i}/{len(jobs)} project/platform combinations', flush=True)
    failures = [x for x in evaluations if x['EvaluationExitCode'] or 'Error' in x]
    report = dict(Head=run('git', '-C', str(root), 'rev-parse', 'HEAD').stdout.strip(),
                  SDK=run('dotnet', '--version').stdout.strip(),
                  Scope='Evaluated project properties/items, Release win-x64 and linux-x64. No restore/build, resolved package-assets or Linux build claim. Owner/disposition review and baseline qualification are separate gates.',
                  Projects=len(candidates), Evaluations=len(evaluations), EvaluationFailures=len(failures),
                  SolutionProjects=len(solution_paths), Evaluated=evaluations)
    options.output.parent.mkdir(parents=True, exist_ok=True)
    options.output.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print(json.dumps({k: v for k, v in report.items() if k != 'Evaluated'}), flush=True)
    return 1 if failures else 0


if __name__ == '__main__':
    raise SystemExit(main())
