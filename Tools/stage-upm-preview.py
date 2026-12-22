"""Stage the proposed All 3.0 package set and local Unity manifest fragments."""
import argparse
import hashlib
import json
from pathlib import Path
import runpy
import shutil
import stat
import tempfile

ROOT = Path(__file__).resolve().parents[1]
GENERATOR = Path('Tools/generate-upm-manifest.py')
VERSIONS = {
    'core': '3.0.0-pre.1',
    'ecs': '0.3.0-pre.1',
    'gas': '3.0.0-pre.1',
    'config': '0.2.0-pre.1',
    'asset': '0.1.0-pre.1',
    'localization': '0.1.0-pre.1',
    'presentation': '0.1.0-pre.1',
    'content': '0.2.0-pre.1',
    'inventory': '0.1.0-pre.1',
    'all': '3.0.0-pre.1',
}


def write_json(path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')


def package_hash(folder):
    hashes = {}
    for path in [folder, *folder.rglob('*')]:
        if path.is_symlink() or getattr(path.lstat(), 'st_file_attributes', 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
            raise ValueError(f'Package snapshots cannot include links: {path}')
        if path.is_file():
            hashes[path.relative_to(folder).as_posix()] = hashlib.sha256(path.read_bytes()).hexdigest()
    return hashlib.sha256(json.dumps(hashes, sort_keys=True).encode('utf-8')).hexdigest()


def prepare(temp, output):
    source = runpy.run_path(str(ROOT / GENERATOR))
    folders, prefix = source['FOLDERS'], source['PREFIX']
    if set(folders) != set(VERSIONS):
        raise ValueError('Preview versions must cover exactly the known packages.')
    # Check the original graph before replacing versions. A stale edge must not
    # become invisible simply because both ends are being staged together.
    source['generate'](['all'], None, None)
    packages = {}
    for key, folder in folders.items():
        relative = Path('Assets') / folder
        src, dst = ROOT / relative, temp / relative
        original_hash = package_hash(src)
        shutil.copytree(src, dst)
        if package_hash(dst) != original_hash:
            raise ValueError(f'Package changed while copying: {src}')
        path = dst / 'package.json'
        package = json.loads(path.read_text(encoding='utf-8-sig'))
        original_version = package['version']
        package['version'] = VERSIONS[key]
        dependencies = package['dependencies']
        for name in dependencies:
            if name.startswith(prefix):
                dependencies[name] = VERSIONS[name[len(prefix):]]
        write_json(path, package)
        packages[key] = {
            'path': relative.as_posix(),
            'originalVersion': original_version,
            'originalSha256': original_hash,
            'dependencies': dependencies,
            'sha256': package_hash(dst),
        }

    (temp / GENERATOR.parent).mkdir()
    shutil.copyfile(ROOT / GENERATOR, temp / GENERATOR)
    staged = runpy.run_path(str(temp / GENERATOR))
    selections = {key: [key] for key in folders}
    selections.update({'inventory-gas': ['inventory', 'gas'], 'gas-config': ['gas', 'config']})
    (temp / 'manifests').mkdir()
    for label, roots in selections.items():
        fragment = staged['generate'](roots, None, None)
        for name, uri in fragment['dependencies'].items():
            if uri.startswith('file:'):
                relative = Path(uri[5:]).relative_to(temp)
                fragment['dependencies'][name] = 'file:' + (output / relative).as_posix()
        write_json(temp / 'manifests' / (label + '.json'), fragment)
    write_json(temp / 'preview.json', {
        'versions': VERSIONS, 'packages': packages, 'selections': selections,
    })


def stage(output):
    if output.exists() or output.is_symlink():
        raise ValueError(f'Output already exists: {output}')
    output = output.resolve()
    for name in ('Assets', 'Tools', 'Packages'):
        source = (ROOT / name).resolve()
        if source in output.parents or output in source.parents or output == source:
            raise ValueError(f'Output overlaps project sources: {output}')
    output.parent.mkdir(parents=True, exist_ok=True)
    # Build and validate before reserving a new destination. Never merge a
    # partial preview into a directory that already contains user files.
    with tempfile.TemporaryDirectory(dir=output.parent, prefix='nf-preview-') as scratch:
        temp = Path(scratch).resolve()
        prepare(temp, output)
        output.mkdir()
        for path in list(temp.iterdir()):
            path.rename(output / path.name)
    return output


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('output', type=Path, help='New directory outside Assets, Tools and Packages')
    args = parser.parse_args()
    try:
        print(stage(args.output))
    except (OSError, ValueError) as error:
        parser.error(str(error))


if __name__ == '__main__':
    main()
