"""Stage Config, GAS-only and combined local UPM projects; only --unity launches the Editor."""
import argparse
import hashlib
import json
from pathlib import Path
import runpy
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
TEST_PROCESS = runpy.run_path(str(ROOT / 'Tools/unity_test_process.py'))
LUBAN = 'com.code-philosophy.luban'
EXPLICIT = 'NexusFramework.GasConfigOfficial.Tests.GasConfigOfficialTests.EditorToolsValidateAndGenerateEmptyProject'
CORE = 'com.nexusframework.core'
CONFIG = 'com.nexusframework.config'
GAS = 'com.nexusframework.gas'
ECS = 'com.nexusframework.ecs'
ADDRESSABLES = 'com.unity.addressables'
GAS_ONLY_TEST = 'StandaloneGasTests.CompilesWithoutConfig'


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def save(path, data):
    path.write_text(json.dumps(data, indent=2, sort_keys=True) + '\n', encoding='utf-8', newline='\n')


def require(ok, message):
    if not ok:
        raise ValueError(message)


def check_template(folder, count):
    tables = ET.parse(folder / 'Tables.xml').findall('.//table')
    names = {t.attrib['input'] for t in tables}
    require(len(names) == len(tables) == count, f'Unexpected table list: {folder}')
    require([p['conf'] for p in read(folder / 'config-pack.json')['packs']] ==
            ['luban.conf', 'Overlay/luban.conf'], f'Unexpected packs: {folder}')
    for conf in ['luban.conf', 'Overlay/luban.conf']:
        read(folder / conf)
    for side in ['Data', 'Overlay']:
        require({p.name for p in (folder / side).glob('*.xlsx')} == names, f'Workbook mismatch: {folder / side}')


def stage(host, luban):
    folders = {CORE: ROOT / 'Assets/NexusFramework'}
    if host.name != 'GasOnly':
        folders.update({CONFIG: ROOT / 'Assets/NexusFramework.Config', LUBAN: luban})
    if host.name != 'Config':
        folders.update({ECS: ROOT / 'Assets/NexusFramework.ECS', GAS: ROOT / 'Assets/NexusFramework.GAS'})
    packages = {key: read(folder / 'package.json') for key, folder in folders.items()}
    for key, package in packages.items():
        require(package['name'] == key, f'Unexpected package in {folders[key]}')
        for name, version in package.get('dependencies', {}).items():
            if not name.startswith('com.unity.'):
                require(name in packages and packages[name]['version'] == version, f'{key} needs {name}@{version}')
    if CONFIG in packages:
        require(set(packages[CONFIG]['dependencies']) == {CORE, LUBAN}, 'Config dependency mismatch')
    for owner, directory, assembly, optional, symbol in [
        (CONFIG, 'Addressables', 'NexusFramework.Config.Addressables', ADDRESSABLES, 'NF_CONFIG_ADDRESSABLES'),
        (GAS, 'Config', 'NexusFramework.GAS.Config', CONFIG, 'NF_CONFIG_AVAILABLE'),
    ]:
        if owner not in folders:
            continue
        folder = folders[owner] / 'Integrations' / directory
        definition = read(folder / (assembly + '.asmdef'))
        require(not (folder / 'package.json').exists() and definition['name'] == assembly
                and optional not in packages[owner]['dependencies']
                and definition['defineConstraints'] == [symbol]
                and any(v['name'] == optional and v['define'] == symbol for v in definition['versionDefines']),
                f'Invalid optional integration: {assembly}')
    deps = {'com.unity.test-framework': '1.1.33'}
    for key, source in folders.items():
        shutil.copytree(source, host / 'Local' / key, ignore=shutil.ignore_patterns('.git', '__pycache__', '~$*'))
        deps[key] = 'file:../Local/' + key
    (host / 'Packages').mkdir()
    save(host / 'Packages/manifest.json', {'dependencies': deps})
    (host / 'ProjectSettings').mkdir()
    shutil.copyfile(ROOT / 'ProjectSettings/ProjectVersion.txt', host / 'ProjectSettings/ProjectVersion.txt')
    if host.name == 'GasOnly':
        tests = host / 'Assets/Tests'
        tests.mkdir(parents=True)
        definition = read(ROOT / 'Assets/Tests/ConfigDataPacks/NexusFramework.Config.Tests.asmdef')
        definition.update(name='StandaloneGas.Tests', rootNamespace='',
                          references=['NexusFramework.GAS', 'UnityEngine.TestRunner', 'UnityEditor.TestRunner'])
        save(tests / 'StandaloneGas.Tests.asmdef', definition)
        (tests / 'StandaloneGasTests.cs').write_text('''using System.Linq;
using NUnit.Framework;
using UnityEditor.Compilation;

public sealed class StandaloneGasTests
{
    [Test]
    public void CompilesWithoutConfig()
    {
        var names = CompilationPipeline.GetAssemblies(AssembliesType.Editor).Select(a => a.name).ToArray();
        Assert.That(names, Does.Contain("NexusFramework.GAS"));
        Assert.That(names, Does.Not.Contain("NexusFramework.GAS.Config"));
        Assert.That(names, Does.Not.Contain("NexusFramework.Config"));
        Assert.That(names, Does.Not.Contain("Luban.Runtime"));
    }
}
''', encoding='utf-8', newline='\n')
        return deps
    tests = Path('Assets/Tests') / ('GasConfigOfficial' if host.name == 'Gas' else 'ConfigDataPacks')
    shutil.copytree(ROOT / tests, host / tests)
    if host.name == 'Gas':
        onboarding = Path('Assets/Tests/GasConfigOnboarding')
        shutil.copytree(ROOT / onboarding, host / onboarding)
        for tool in ['ConfigDataPacks', 'Luban', 'Luban.Agent']:
            shutil.copytree(ROOT / 'Tools' / tool, host / 'Tools' / tool, ignore=shutil.ignore_patterns('__pycache__'))
        for file in ['ConfigDataPacks/config_data_packs.py', 'Luban/Luban.dll', 'Luban.Agent/Luban.Agent.dll']:
            require((host / 'Tools' / file).is_file(), f'Missing tool: {file}')
        check_template(host / 'Tools/ConfigDataPacks/Template', 1)
        editor = host / 'Local' / GAS / 'Editor/ConfigOnboarding'
        check_template(editor / 'Template', 11)
        meta = (editor / 'Template/Tables.xml.meta').read_text(encoding='utf-8-sig')
        require('guid: 5f2f84c228e94762b169c8f737b1cb51' in meta, 'Template GUID mismatch')
    else:
        for pack in ['core', 'com.nexus.resources']:
            fixture = Path('Resources/DataPacks') / pack / 'tbconfigdemoprobe.json'
            (host / 'Assets' / fixture).parent.mkdir(parents=True)
            shutil.copyfile(ROOT / 'Assets/ConfigDemo' / fixture, host / 'Assets' / fixture)
    return deps


def check_xml(xml, suite):
    root = ET.parse(xml).getroot()
    cases = root.findall('.//test-case')
    passed = [c for c in cases if c.get('result') == 'Passed']
    skipped = [c.get('fullname') for c in cases if c.get('result') == 'Skipped']
    require(root.get('result') == 'Passed' and len(cases) == len(passed) + len(skipped), f'Failed cases: {xml}')
    if suite in ('GasOnly', 'GasExplicit'):
        expected = GAS_ONLY_TEST if suite == 'GasOnly' else EXPLICIT
        require(len(cases) == len(passed) == 1 and passed[0].get('fullname') == expected, f'Wrong test: {xml}')
    elif suite == 'Gas':
        official = EXPLICIT.rsplit('.', 1)[0] + '.'
        # The workspace still shares the published legacy Config version. Test the API Unity actually exposes.
        config = read(xml.parent / 'Gas/Local' / CONFIG / 'package.json')
        expected = ('LegacyConfigExposesTableBridgeWithoutGameplayCatalog' if config['version'] == '0.1.0-pre.1'
                    else 'SameRowInDistinctTablesDeliversIndependentTypedGameplayObjects')
        require(sum(c.get('fullname', '').startswith(official) for c in passed) >= 9
                and any(c.get('name') == expected for c in passed)
                and skipped == [EXPLICIT], f'Incomplete GAS suite: {xml}')
    else:
        require(len(passed) >= 48 and not skipped, f'Incomplete Config suite: {xml}')


def stage_presets(host):
    tools = ROOT / 'Tools/ConfigDataPacks'
    output = host.parent / 'PresetInput'
    command = [sys.executable, '-I', tools / 'config_data_packs.py', 'generate',
               tools / 'Template/config-pack.json', '--output-root', output]
    subprocess.run(command, check=True)
    subprocess.run([*command, '--check'], check=True)
    tests = host / 'Assets/Tests/ConfigDataPacks/Editor'
    shutil.copytree(output / 'Generated', tests / 'PresetRows')
    shutil.copyfile(tools / 'PresetCatalogTests.cs', tests / 'PresetCatalogTests.cs')
    for path in (output / 'Resources').rglob('*.json'):
        fixture = host / 'Assets' / path.relative_to(output)
        require(read(fixture) == read(path), f'Generated input differs from fixture: {fixture}')


def run(unity, host, suite, deps, timeout=TEST_PROCESS['DEFAULT_TIMEOUT']):
    prefix = host.parent / suite
    xml = prefix.with_suffix('.xml')
    cmd = [unity, '-projectPath', host, '-batchmode', '-nographics', '-runTests', '-testPlatform', 'EditMode',
           '-testResults', xml, '-logFile', prefix.with_suffix('.log')]
    if suite == 'GasExplicit':
        cmd.extend(['-testFilter', EXPLICIT])
    state = {}
    try:
        code = TEST_PROCESS['run_unity'](cmd, xml, state, timeout).returncode
    except subprocess.TimeoutExpired:
        code = 'timeout'
    save(prefix.with_suffix('.json'), dict(state, code=code))
    check_xml(xml, suite)
    lock = read(host / 'Packages/packages-lock.json')['dependencies']
    for key in (CONFIG, LUBAN, GAS, ECS, ADDRESSABLES):
        require((key in lock) == (key in deps), f'{suite}: unexpected resolution for {key}')
    assemblies = host / 'Library/ScriptAssemblies'
    for name, expected in [('NexusFramework.Config.Addressables', False),
                           ('NexusFramework.GAS.Config', GAS in deps and CONFIG in deps),
                           ('NexusFramework.GAS', GAS in deps), ('NexusFramework.Config', CONFIG in deps)]:
        require((assemblies / (name + '.dll')).is_file() == expected, f'{suite}: unexpected assembly state for {name}')
    require(code == 0, f'{suite}: Unity exit {code}')
    for key, spec in deps.items():
        if spec.startswith('file:'):
            require(lock[key]['source'] == 'local' and lock[key]['version'] == spec, f'Not local: {key}')
    print(suite, 'PASS', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('output', type=Path)
    parser.add_argument('--luban', type=Path)
    parser.add_argument('--compare', type=Path, help='Previous inputs.json')
    parser.add_argument('--unity', type=Path, help='Path to Unity.exe')
    parser.add_argument('--timeout', type=int, default=TEST_PROCESS['DEFAULT_TIMEOUT'],
                        help='Total seconds per Unity process, including exit (default %(default)s)')
    parser.add_argument('--presets-only', action='store_true',
                        help='Stage only Core, Config and Luban with freshly generated preset mappings.')
    args = parser.parse_args()
    revision = read(ROOT / 'Packages/packages-lock.json')['dependencies'][LUBAN]['hash']
    luban = (args.luban or ROOT / 'Library/PackageCache' / f'{LUBAN}@{revision[:10]}').resolve()
    out = args.output.resolve()
    require(not out.is_relative_to(ROOT) and not out.is_relative_to(luban), 'Use a fresh directory outside the sources')
    out.mkdir(parents=True, exist_ok=False)
    names = ('Config',) if args.presets_only else ('Config', 'GasOnly', 'Gas')
    hosts = {name: stage(out / name, luban) for name in names}
    if args.presets_only:
        stage_presets(out / 'Config')
    inputs = {p.relative_to(out).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
              for p in out.rglob('*') if p.is_file()}
    save(out / 'inputs.json', inputs)
    if args.compare:
        old = read(args.compare)
        changes = sorted(k for k in old.keys() | inputs.keys() if old.get(k) != inputs.get(k))
        require(not changes, f'Input differences: {len(changes)}; first: {changes[:5]}')
    print('Staged', out, 'Expected Luban revision:', revision, flush=True)
    if args.unity:
        failures = []
        for suite in (('Config',) if args.presets_only else ('GasOnly', 'GasExplicit', 'Gas', 'Config')):
            host = 'Gas' if suite == 'GasExplicit' else suite
            try:
                run(args.unity.resolve(), out / host, suite, hosts[host], args.timeout)
                if args.presets_only:
                    cases = ET.parse(out / 'Config.xml').findall('.//test-case')
                    require(sum('.PresetCatalogTests.' in c.get('fullname', '') for c in cases) >= 6,
                            'Missing preset mapping tests')
            except (ValueError, FileNotFoundError, ET.ParseError) as error:
                failures.append(suite)
                print(suite, 'FAILED:', error, flush=True)
        if failures:
            raise SystemExit('Failed suites: ' + ', '.join(failures))


if __name__ == '__main__':
    main()
