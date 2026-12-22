"""Run Core contracts in a fresh Unity project with no other NF packages."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
CORE = 'com.nexusframework.core'


def run(unity, out):
    out.mkdir(parents=True, exist_ok=True)
    host = Path(tempfile.mkdtemp(prefix='core-', dir=out.resolve()))
    print(f'Host: {host}', flush=True)
    shutil.copytree(ROOT / 'Tools/CoreContracts', host / 'Assets/Editor')
    (host / 'ProjectSettings').mkdir()
    shutil.copy(ROOT / 'ProjectSettings/ProjectVersion.txt', host / 'ProjectSettings')
    (host / 'Packages').mkdir()
    package = 'file:' + (ROOT / 'Assets/NexusFramework').as_posix()
    (host / 'Packages/manifest.json').write_text(
        json.dumps({'dependencies': {CORE: package}}), encoding='utf-8')
    log = host / 'contracts.log'
    result = subprocess.run([unity, '-batchmode', '-nographics', '-projectPath', host,
                             '-executeMethod', 'CoreContractProbe.Run', '-quit', '-logFile', log],
                            timeout=360)
    lines = log.read_text(encoding='utf-8', errors='replace').splitlines()
    for line in lines:
        if 'CORE_CONTRACT' in line or 'error CS' in line or 'Exception:' in line:
            print(line)
    result.check_returncode()
    deps = json.loads((host / 'Packages/packages-lock.json').read_text(encoding='utf-8-sig'))['dependencies']
    if (set(deps) != {CORE, 'com.unity.modules.jsonserialize'} or deps[CORE]['source'] != 'local'
            or deps[CORE]['version'] != package or deps['com.unity.modules.jsonserialize']['source'] != 'builtin'):
        raise RuntimeError(f'Unexpected package resolution: {deps}')
    if 'CORE_CONTRACT_PASS' not in lines:
        raise RuntimeError(f'No completion marker in {log}')
    print('Core only, exit 0')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--unity', required=True, type=Path)
    parser.add_argument('--out', type=Path, default=ROOT / 'TestResults/CoreContracts')
    args = parser.parse_args()
    run(args.unity, args.out)
