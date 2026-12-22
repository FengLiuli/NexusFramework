import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
PREFIX = 'com.nexusframework.'
LUBAN = 'com.code-philosophy.luban'
PREVIEW = '0.1.0-pre.1'
# Keep the checked-in and staged sets independent of the manifest generator.
ALL_SETS = {
    PREVIEW: ('2.2.0', '0.2.0-pre.2', '2.2.1', PREVIEW, PREVIEW),
    '3.0.0-pre.1': ('3.0.0-pre.1', '0.3.0-pre.1', '3.0.0-pre.1', '0.2.0-pre.1', '0.2.0-pre.1'),
}


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


class ManifestTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        self.script = self.root / 'Tools/generate-upm-manifest.py'
        self.script.parent.mkdir()
        shutil.copyfile(ROOT / 'Tools' / self.script.name, self.script)
        self.assets = self.root / 'Assets'
        for suffix in ('', '.ECS', '.GAS', '.Config', '.Content', '.Asset', '.Localization', '.Presentation', '.All'):
            target = self.assets / ('NexusFramework' + suffix)
            target.mkdir(parents=True)
            shutil.copyfile(ROOT / 'Assets' / target.name / 'package.json', target / 'package.json')
        self.inventory = self.root / 'External Packages/Inventory'
        self.all_package = read(self.assets / 'NexusFramework.All/package.json')
        self.assertIn(self.all_package['version'], ALL_SETS)
        self.versions = dict(zip(('core', 'ecs', 'gas', 'config', 'content'),
                                 ALL_SETS[self.all_package['version']]))
        self.host = self.root / 'Consumer/Packages/manifest.json'
        self.host.parent.mkdir(parents=True)
        self.host.write_text('{"dependencies":{"other":"1.0.0"}}', encoding='utf-8')

    def package(self, folder, name, version, dependencies):
        folder.mkdir(parents=True, exist_ok=True)
        (folder / 'package.json').write_text(json.dumps({
            'name': name, 'version': version, 'dependencies': dependencies
        }), encoding='utf-8')

    def invoke(self, *args, error=None):
        before = self.host.read_bytes()
        result = subprocess.run([sys.executable, '-I', self.script, *args], cwd=self.host.parents[1],
                                capture_output=True, encoding='utf-8', errors='replace')
        self.assertEqual(self.host.read_bytes(), before)
        if error:
            self.assertNotEqual(result.returncode, 0)
            self.assertEqual(result.stdout, '')
            self.assertIn(error, result.stderr)
            return
        self.assertEqual(result.returncode, 0, result.stderr)
        fragment = json.loads(result.stdout)
        self.assertEqual(set(fragment), {'dependencies'})
        return fragment['dependencies']

    def test_all_declares_nine_exact_versions(self):
        package = self.all_package
        self.assertEqual(package['name'], PREFIX + 'all')
        self.assertEqual(package['dependencies'], {
            **{PREFIX + key: version for key, version in self.versions.items()},
            PREFIX + 'inventory': PREVIEW,
            PREFIX + 'asset': PREVIEW, PREFIX + 'localization': PREVIEW, PREFIX + 'presentation': PREVIEW,
        })

    def test_all_requires_inventory_without_partial_output(self):
        self.invoke('all', error='--inventory')

    def test_all_with_external_inventory_and_pinned_luban(self):
        self.package(self.inventory, PREFIX + 'inventory', PREVIEW, {PREFIX + 'core': self.versions['core']})
        deps = self.invoke('all', '--inventory', self.inventory)
        self.assertEqual(set(deps), {PREFIX + key for key in
                         ('all', 'core', 'ecs', 'gas', 'config', 'content', 'inventory',
                          'asset', 'localization', 'presentation')} | {LUBAN})
        self.assertEqual(deps[PREFIX + 'inventory'], 'file:' + self.inventory.as_posix())
        self.assertEqual(deps[LUBAN], read(ROOT / 'Packages/manifest.json')['dependencies'][LUBAN])
        self.assertRegex(deps[LUBAN], r'^https://.+\.git#[a-f0-9]{40}$')

    def test_selected_packages_without_inventory_or_all(self):
        deps = self.invoke('gas', 'content', 'config', 'gas')
        self.assertEqual(set(deps), {PREFIX + key for key in
                         ('core', 'ecs', 'gas', 'config', 'content', 'asset', 'localization')} | {LUBAN})

    def test_independent_packages_only_bring_core(self):
        for name in ('asset', 'localization', 'presentation'):
            with self.subTest(package=name):
                self.assertEqual(set(self.invoke(name)), {PREFIX + 'core', PREFIX + name})

    def test_content_requires_asset_and_localization_but_no_table_or_gameplay_package(self):
        self.assertEqual(set(self.invoke('content')),
                         {PREFIX + key for key in ('core', 'content', 'asset', 'localization')})

    def test_gas_only_resolves_transitive_sources_without_luban(self):
        self.assertEqual(self.invoke('gas'), {
            PREFIX + key: 'file:' + (self.assets / directory).as_posix()
            for key, directory in [('core', 'NexusFramework'), ('ecs', 'NexusFramework.ECS'), ('gas', 'NexusFramework.GAS')]
        })

    def test_inventory_can_use_default_path_and_transitive_config(self):
        self.package(self.assets / 'NexusFramework.Inventory', PREFIX + 'inventory', PREVIEW,
                     {PREFIX + 'config': self.versions['config']})
        deps = self.invoke('inventory')
        self.assertEqual(set(deps), {PREFIX + 'inventory', PREFIX + 'config', PREFIX + 'core', LUBAN})

    def test_local_luban_must_match_config(self):
        folder = self.root / 'Luban Unity'
        self.package(folder, LUBAN, '1.2.0', {})
        self.assertEqual(self.invoke('config', '--luban', folder)[LUBAN], 'file:' + folder.as_posix())
        self.package(folder, LUBAN, '1.1.0', {})
        self.invoke('config', '--luban', folder, error='expected 1.2.0')

    def test_wrong_inventory_identity_and_version_are_rejected(self):
        self.package(self.inventory, PREFIX + 'content', PREVIEW, {})
        self.invoke('all', '--inventory', self.inventory, error='Expected ' + PREFIX + 'inventory')
        self.package(self.inventory, PREFIX + 'inventory', '0.2.0', {})
        self.invoke('all', '--inventory', self.inventory, error='expected ' + PREVIEW)

    def test_conflicting_transitive_requirement_is_not_hidden_by_first_visit(self):
        self.package(self.inventory, PREFIX + 'inventory', PREVIEW, {PREFIX + 'core': '2.1.2'})
        self.invoke('core', 'inventory', '--inventory', self.inventory, error='expected 2.1.2')

    def test_unknown_source_and_cycle_are_rejected(self):
        self.package(self.inventory, PREFIX + 'inventory', PREVIEW, {PREFIX + 'other': PREVIEW})
        self.invoke('inventory', '--inventory', self.inventory, error='No local package')
        self.package(self.inventory, PREFIX + 'inventory', PREVIEW, {PREFIX + 'inventory': PREVIEW})
        self.invoke('inventory', '--inventory', self.inventory, error='Circular dependency')


if __name__ == '__main__':
    unittest.main()
