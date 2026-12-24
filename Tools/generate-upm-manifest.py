"""Print a mergeable Unity manifest fragment without touching the consumer project."""
import argparse
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PREFIX = 'com.nexusframework.'
# release-upm.py and stage-upm-preview.py use this exact All release set.
FOLDERS = {
    'core': 'NexusFramework',
    'ecs': 'NexusFramework.ECS',
    'gas': 'NexusFramework.GAS',
    'config': 'NexusFramework.Config',
    'asset': 'NexusFramework.Asset',
    'localization': 'NexusFramework.Localization',
    'presentation': 'NexusFramework.Presentation',
    'content': 'NexusFramework.Content',
    'inventory': 'NexusFramework.Inventory',
    'all': 'NexusFramework.All',
}
LOCAL_FOLDERS = {**FOLDERS, 'ai': 'NexusFramework.AI'}
LUBAN = 'com.code-philosophy.luban'
LUBAN_URL = 'https://github.com/focus-creative-games/luban_unity.git#061314200e2f03307c4d90b448e1de7b85431905'


def read_package(folder, name):
    path = folder / 'package.json'
    if not path.is_file():
        hint = ' Use --inventory PATH to specify the Inventory package directory.' if name == PREFIX + 'inventory' else ''
        raise ValueError(f'Missing package {name}: {path}.{hint}')
    package = json.loads(path.read_text(encoding='utf-8-sig'))
    if not isinstance(package, dict) or package.get('name') != name:
        raise ValueError(f'Expected {name} in {path}')
    if not isinstance(package.get('version'), str) or not package['version']:
        raise ValueError(f'Missing version in {path}')
    dependencies = package.get('dependencies', {})
    if not isinstance(dependencies, dict) or not all(isinstance(v, str) and v for v in dependencies.values()):
        raise ValueError(f'Invalid dependencies in {path}')
    return package['version'], dependencies


def generate(packages, inventory, luban):
    # Standalone packages are opt-in, including when generating a combined fragment.
    packages = tuple(packages)
    folders = {PREFIX + key: ROOT / 'Assets' / folder for key, folder in LOCAL_FOLDERS.items()
               if key in FOLDERS or key in packages}
    if inventory:
        folders[PREFIX + 'inventory'] = inventory
    if luban:
        folders[LUBAN] = luban
    sources = {}
    versions = {}
    visiting = set()

    def visit(name, required=None):
        if name in visiting:
            raise ValueError(f'Circular dependency: {name}')
        if name in versions:
            version = versions[name]
        elif name in folders:
            folder = folders[name].resolve()
            version, dependencies = read_package(folder, name)
            if name == PREFIX + 'all' and set(dependencies) != {PREFIX + key for key in FOLDERS if key != 'all'}:
                raise ValueError('All must declare each individual NexusFramework package exactly once.')
            visiting.add(name)
            for dependency, expected in dependencies.items():
                if not dependency.startswith('com.unity.'):
                    visit(dependency, expected)
            visiting.remove(name)
            sources[name] = 'file:' + folder.as_posix()
        elif name == LUBAN:
            version = '1.2.0'
            sources[name] = LUBAN_URL
        else:
            raise ValueError(f'No local package or pinned source for {name}')
        if required is not None and version != required:
            raise ValueError(f'{name}: expected {required}, found {version}')
        versions[name] = version

    for key in packages:
        visit(PREFIX + key)
    return {'dependencies': sources}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('packages', nargs='+', choices=LOCAL_FOLDERS, help='One or more local package roots')
    parser.add_argument('--inventory', type=Path, help='Inventory package directory containing package.json')
    parser.add_argument('--luban', type=Path, help='Local Luban Unity package instead of pinned Git')
    args = parser.parse_args()
    try:
        fragment = generate(args.packages, args.inventory, args.luban)
    except (OSError, ValueError) as error:
        parser.error(str(error))
    print(json.dumps(fragment, indent=2, sort_keys=True))


if __name__ == '__main__':
    main()
