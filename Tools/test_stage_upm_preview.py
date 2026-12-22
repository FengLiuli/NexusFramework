import json
from pathlib import Path
import runpy
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
STAGE = runpy.run_path(str(ROOT / 'Tools/stage-upm-preview.py'))
PREFIX = 'com.nexusframework.'


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


class PreviewTests(unittest.TestCase):
    def test_isolated_snapshot_and_install_sources(self):
        with tempfile.TemporaryDirectory() as temp:
            output = STAGE['stage'](Path(temp) / 'Local Preview')
            report = read(output / 'preview.json')
            packages = report['packages']
            self.assertEqual(len(packages), 10)
            self.assertEqual(report['versions']['all'], '3.0.0-pre.1')
            self.assertEqual(packages['all']['dependencies'], {
                PREFIX + key: version for key, version in report['versions'].items() if key != 'all'
            })
            for key, info in packages.items():
                source = ROOT / info['path']
                copy = output / info['path']
                self.assertEqual(STAGE['package_hash'](source), info['originalSha256'])
                self.assertEqual(STAGE['package_hash'](copy), info['sha256'])
                original = read(source / 'package.json')
                staged = read(copy / 'package.json')
                self.assertEqual(original['version'], info['originalVersion'])
                self.assertEqual(staged['version'], report['versions'][key])
                self.assertEqual(staged['dependencies'], info['dependencies'])
                self.assertEqual(staged, dict(original, version=staged['version'], dependencies={
                    name: report['versions'][name[len(PREFIX):]] if name.startswith(PREFIX) else value
                    for name, value in original['dependencies'].items()
                }))
            generator = runpy.run_path(str(output / 'Tools/generate-upm-manifest.py'))
            self.assertEqual(set(report['selections']), set(packages) | {'gas-config', 'inventory-gas'})
            for name, selection in report['selections'].items():
                actual = read(output / 'manifests' / (name + '.json'))
                self.assertEqual(actual, generator['generate'](selection, None, None))
                for package, url in actual['dependencies'].items():
                    if package.startswith(PREFIX):
                        target = output / packages[package[len(PREFIX):]]['path']
                        self.assertEqual(url, 'file:' + target.as_posix())
                        self.assertTrue((target / 'package.json').is_file())

    def test_rejects_existing_directory_and_nested_source(self):
        with tempfile.TemporaryDirectory() as temp:
            keep = Path(temp) / 'keep.txt'
            keep.write_bytes(b'original')
            with self.assertRaisesRegex(ValueError, 'already exists'):
                STAGE['stage'](Path(temp))
            self.assertEqual(keep.read_bytes(), b'original')
        for directory in ('Assets', 'Packages', 'Tools'):
            with self.assertRaisesRegex(ValueError, 'overlaps'):
                STAGE['stage'](ROOT / directory / 'NestedPreview')


if __name__ == '__main__':
    unittest.main()
