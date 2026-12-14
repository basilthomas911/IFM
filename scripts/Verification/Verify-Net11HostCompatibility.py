"""Run isolated CLR host/configuration probes; never starts IFM or connects to a provider."""
import argparse
import json
from pathlib import Path
import subprocess


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--artifacts', required=True, type=Path)
    parser.add_argument('--output', required=True, type=Path)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    rows = []
    for target in ('net10.0', 'net11.0'):
        assembly = args.artifacts / 'bin/Net11HostCompatibilityProbe' / ('release_' + target) / 'Net11HostCompatibilityProbe.dll'
        for mode in ('configuration', 'shutdown', 'fault-ignore', 'fault-stop'):
            capture = args.output / f'host-{target}-{mode}.json'
            capture.unlink(missing_ok=True)  # A failed probe cannot inherit an earlier success.
            run = subprocess.run(['dotnet', str(assembly), mode, str(capture)], capture_output=True, text=True, timeout=20)
            (args.output / f'host-{target}-{mode}.stderr.log').write_text(run.stderr, encoding='utf-8')
            data = json.loads(capture.read_text(encoding='utf-8'))
            expected_failure = target == 'net11.0' and mode == 'fault-stop'
            assert (run.returncode != 0) == expected_failure, (target, mode, run.returncode)
            assert data['Runtime'].startswith('.NET ' + target[3:5] + '.'), data['Runtime']
            observed = data['Observations']
            if mode == 'configuration':
                assert observed == dict(Empty='baseline' if target == 'net10.0' else '', Null='baseline', Set='override', Missing=None)
            else:
                trace = observed['Trace']
                assert all(item in trace for item in ('host-started', 'worker-entered', 'worker-exited', 'host-stopped', 'worker-disposed'))
                assert trace.index('worker-exited') < trace.index('worker-disposed')
                assert (observed['Failure'] == 'System.InvalidOperationException') == expected_failure
                if mode == 'shutdown':
                    assert 'worker-canceled' in trace and 'worker-fault' not in trace
                else:
                    assert 'worker-fault' in trace
                    assert ('stopping-signaled' in trace) == (mode == 'fault-stop')
            rows.append(dict(Target=target, ProcessExit=run.returncode, **data))
    (args.output / 'host-comparison.json').write_text(json.dumps(rows, indent=2) + '\n', encoding='utf-8')
    print('PASS: 8 actual-runtime host/configuration probes; normal cancellation/disposal and Ignore preserved; .NET 11 StopHost fault remains a failing process.')


if __name__ == '__main__':
    main()
