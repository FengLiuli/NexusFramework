"""Run the Core-only numerical checks in a fresh local UPM host."""
import argparse
import csv
import json
from pathlib import Path
import shutil
import subprocess
import tempfile


ROOT = Path(__file__).resolve().parents[1]


def run(unity, host, package_dir):
    host.mkdir(exist_ok=True)
    print('Project:', host, flush=True)
    for folder in ['Assets/Editor', 'ProjectSettings', 'Packages']:
        (host / folder).mkdir(parents=True)
    shutil.copy(ROOT / 'Tools/CoreNumericProbe.cs', host / 'Assets/Editor')
    shutil.copy(ROOT / 'ProjectSettings/ProjectVersion.txt', host / 'ProjectSettings')
    core = 'com.nexusframework.core'
    package = 'file:' + package_dir.as_posix()
    (host / 'Packages/manifest.json').write_text(json.dumps({'dependencies': {core: package}}), encoding='utf-8')
    log = host / 'probe.log'
    subprocess.run([unity, '-batchmode', '-nographics', '-projectPath', host,
                    '-executeMethod', 'CoreNumericProbe.Run', '-quit', '-logFile', log], check=True)
    deps = json.loads((host / 'Packages/packages-lock.json').read_text(encoding='utf-8-sig'))['dependencies']
    if (set(deps) != {core, 'com.unity.modules.jsonserialize'} or deps[core]['source'] != 'local'
            or deps[core]['version'] != package or deps['com.unity.modules.jsonserialize']['source'] != 'builtin'):
        raise RuntimeError(f'Unexpected package resolution: {deps}')
    if 'CORE_NUMERIC_PASS' not in log.read_text(encoding='utf-8', errors='replace'):
        raise RuntimeError('Missing completion marker')
    return read_rows(host)


def read_rows(host):
    with (host / 'results.csv').open(encoding='utf-8-sig', newline='') as stream:
        rows = list(csv.DictReader(stream))
    keyed = {tuple(row[k] for k in list(row)[:5]): row for row in rows}
    if len(rows) != 18 or len(keyed) != 18:
        raise RuntimeError(f'Incomplete measurement matrix: {host}')
    return keyed


def compare(unity, out, source, serial):
    baseline, indexed = out / 'baseline', out / 'indexed'
    if not (serial / 'package.json').is_file() or serial == source:
        raise ValueError('Provide a separate pre-index Core package as the baseline.')
    shutil.copytree(serial, baseline)
    shutil.copytree(source, indexed)
    runs = [run(unity, out / f'{i}-{pkg.name}', pkg)
            for i, pkg in enumerate((baseline, indexed, indexed, baseline))]
    write_comparison(out, runs)


def write_comparison(out, runs):
    if any(run_rows.keys() != runs[0].keys() for run_rows in runs):
        raise RuntimeError('Unmatched workloads')
    with (out / 'comparison.csv').open('w', encoding='utf-8', newline='') as stream:
        writer = csv.writer(stream)
        writer.writerow(list(next(iter(runs[0].values())))[:5] + [
            'base1_us', 'index1_us', 'index2_us', 'base2_us', 'speedup', 'heap_diff_kib',
            'base1_growth_B', 'index1_growth_B', 'index2_growth_B', 'base2_growth_B',
            'base1_windows', 'index1_windows', 'index2_windows', 'base2_windows'])
        for key in runs[0]:
            rows = [r[key] for r in runs]
            times = [float(r['median_us_per_step']) for r in rows]
            heap = [int(r['heap_delta_bytes']) for r in rows]
            gain = (times[0] + times[3]) / (times[1] + times[2])
            cost = (heap[1] + heap[2] - heap[0] - heap[3]) / 2048
            writer.writerow([*key, *times, round(gain, 3), cost,
                             *(r['estimated_heap_growth_bytes_per_step'] for r in rows),
                             *(r['valid_windows'] for r in rows)])
    print((out / 'comparison.csv').read_text(encoding='utf-8'))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--unity', type=Path, required=True)
    parser.add_argument('--compare-index', type=Path, metavar='SERIAL_CORE', help='Compare against a pre-index Core package directory')
    args = parser.parse_args()
    logs = ROOT / 'Logs/P007'
    logs.mkdir(parents=True, exist_ok=True)
    source = ROOT / 'Assets/NexusFramework'
    if args.compare_index:
        compare(args.unity.resolve(), Path(tempfile.mkdtemp(prefix='index-', dir=logs)), source, args.compare_index.resolve())
    else:
        host = Path(tempfile.mkdtemp(prefix='core-', dir=logs))
        run(args.unity.resolve(), host, source)
        print((host / 'results.csv').read_text(encoding='utf-8-sig'))
    print('CORE_NUMERIC_PASS')


if __name__ == '__main__':
    main()
