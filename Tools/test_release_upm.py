"""Exercise fail-closed checks on published artifacts, without modifying the working tree."""
import copy
from pathlib import Path
import runpy
import unittest

TOOLS = Path(__file__).resolve().parent
R = runpy.run_path(str(TOOLS / 'release-upm.py'))
ROOT = TOOLS.parent


@unittest.skipUnless((ROOT / 'Release/manifest.json').is_file(), 'No release assembled')
class ReleaseTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.revision = R['read'](ROOT / 'Release/manifest.json')['revision']
        cls.versions = R['versions']()
        cls.packs = {k: R['read'](ROOT / R['knowledge_path'](k)) for k in R['FOLDERS']}

    def test_manifest_and_plans_match(self):
        expected = R['products'](self.packs, self.revision, self.versions)
        for name, data in expected.items():
            self.assertEqual(data, R['read'](ROOT / 'Release' / name))
        self.assertEqual(len(expected['atlas/all.json']['packages']), 10)
        self.assertEqual(len(expected['atlas/inventory.json']['packages']), 3)
        self.assertEqual(len(expected['atlas/inventory-gas.json']['packages']), 5)
        self.assertTrue(all(url.startswith('https://') for url in
                            expected['upm/all.json']['dependencies'].values()))

    def test_wrong_revision_version_and_digest(self):
        for key, value in [('revision', '0' * 40), ('version', '0.0.0'), ('digest', '0' * 64),
                           ('component', 'com.nexusframework.inventory')]:
            with self.subTest(field=key), self.assertRaises(ValueError):
                R['check_pack'](dict(self.packs['core'], **{key: value}), 'core', self.revision, self.versions)

    def test_missing_knowledge_and_mismatched_targets(self):
        partial = dict(self.packs)
        del partial['inventory']
        with self.assertRaises((ValueError, KeyError)):
            R['products'](partial, self.revision, self.versions)
        bad = copy.deepcopy(self.packs['inventory'])
        bad['members'][0]['data']['title'] = 'modified'
        with self.assertRaisesRegex(ValueError, 'digest'):
            R['check_pack'](bad, 'inventory', self.revision, self.versions)


if __name__ == '__main__':
    unittest.main()
