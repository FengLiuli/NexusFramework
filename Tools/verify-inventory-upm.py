"""Run the production Inventory behavior tests without the battle or load fixtures."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def run(unity, out):
    out.mkdir(exist_ok=True, parents=True)
    host = Path(tempfile.mkdtemp(dir=out.resolve(), prefix='inventory-'))
    print('Host:', host, flush=True)
    luban = 'com.code-philosophy.luban'
    rev = read(ROOT / 'Packages/packages-lock.json')['dependencies'][luban]['hash']
    sources = [ROOT / 'Assets' / name for name in
               ['NexusFramework', 'NexusFramework.Config', 'NexusFramework.Inventory']]
    sources.append(ROOT / 'Library/PackageCache' / f'{luban}@{rev[:10]}')
    deps = {'com.unity.test-framework': '1.1.33'}
    for source in sources:
        name = read(source / 'package.json')['name']
        shutil.copytree(source, host / 'Local' / name, ignore=shutil.ignore_patterns('.git', '__pycache__'))
        deps[name] = f'file:../Local/{name}'

    for name in ['Packages', 'Assets/Tests', 'ProjectSettings']:
        (host / name).mkdir(parents=True)
    (host / 'Packages/manifest.json').write_text(json.dumps({'dependencies': deps}), encoding='utf-8')
    shutil.copy(ROOT / 'ProjectSettings/ProjectVersion.txt', host / 'ProjectSettings')
    production = ROOT / 'Assets/Tests/Inventory/Production'
    shutil.copy(production / 'InventoryServiceTests.cs', host / 'Assets/Tests')
    asmdef = 'NexusFramework.Inventory.Production.Tests.asmdef'
    assembly = read(production / asmdef)
    assembly['references'] = ['NexusFramework', 'NexusFramework.Config', 'NexusFramework.Inventory',
                              'Luban.Runtime', 'UnityEngine.TestRunner', 'UnityEditor.TestRunner']
    (host / 'Assets/Tests' / asmdef).write_text(json.dumps(assembly), encoding='utf-8')
    (host / 'Assets/csc.rsp').write_text('-define:NF_INVENTORY_STANDALONE\n', encoding='utf-8')
    xml = host / 'Inventory.xml'
    log = host / 'Inventory.log'
    result = subprocess.run([unity, '-batchmode', '-nographics', '-projectPath', host, '-runTests',
                             '-testPlatform', 'EditMode', '-testResults', xml, '-logFile', log], timeout=360)
    print('Exit:', result.returncode)
    if not xml.is_file():
        print('\n'.join(line for line in log.read_text(encoding='utf-8', errors='replace').splitlines()
                        if 'error CS' in line))
        raise RuntimeError(f'Missing results, see {log}')
    cases = ET.parse(xml).findall('.//test-case')
    failed = [case for case in cases if case.get('result') != 'Passed']
    for case in failed:
        print(case.get('fullname'), case.findtext('failure/message'), case.findtext('failure/stack-trace'))
    result.check_returncode()
    lock = read(host / 'Packages/packages-lock.json')['dependencies']
    packages = {name for name in lock if name.startswith('com.nexusframework.')}
    if packages != {'com.nexusframework.core', 'com.nexusframework.config', 'com.nexusframework.inventory'}:
        raise RuntimeError(f'Unexpected framework packages: {packages}')
    if any(lock[name]['source'] != 'local' or lock[name]['version'] != path
           for name, path in deps.items() if path.startswith('file:')):
        raise RuntimeError('Unexpected local package resolution')
    parity = [case for case in cases if 'DefinitionSourcesPreserveOwnership' in case.get('fullname', '')]
    if failed or len(cases) < 17 or len(parity) != 2:
        raise RuntimeError(f'Incomplete Inventory suite: {len(cases)} cases, {len(failed)} not passed')
    print(f'Inventory PASS ({len(cases)} tests, two definition sources, no GAS or ECS)')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--unity', type=Path, required=True)
    parser.add_argument('--out', type=Path, default=ROOT / 'TestResults/InventoryContracts')
    args = parser.parse_args()
    run(args.unity, args.out)
