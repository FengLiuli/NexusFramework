"""Build and check Git UPM release files from reviewed native NexusAtlas exports."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import runpy
import subprocess

ROOT = Path(__file__).resolve().parents[1]
GEN = runpy.run_path(str(ROOT / 'Tools/generate-upm-manifest.py'))
FOLDERS, PREFIX = GEN['FOLDERS'], GEN['PREFIX']
ORIGIN = 'https://github.com/FengLiuli/NexusFramework.git'
GROUPS = {key: [key] for key in FOLDERS}
GROUPS.update({'inventory-gas': ['inventory', 'gas'], 'gas-config': ['gas', 'config'],
               'content-config': ['content', 'config'], 'localization-config': ['localization', 'config']})


def git(*args):
    return subprocess.check_output(['git', *args], cwd=ROOT, text=True, encoding='utf-8').strip()


def check(ok, message):
    if not ok:
        raise ValueError(message)


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def knowledge_path(key):
    return Path('Assets', FOLDERS[key], 'Documentation~', 'Atlas', key + '.atlas.json')


def versions():
    GEN['generate'](['all'], None, None)
    return {k: read(ROOT / 'Assets' / folder / 'package.json')['version'] for k, folder in FOLDERS.items()}


def check_pack(pack, key, revision, numbers):
    name = PREFIX + key
    check(pack['format'] == 'atlas-knowledge/2' and pack['component'] == name, 'Wrong component ' + key)
    check(pack['release'] == 'all-v' + numbers['all'] and pack['revision'] == revision and
          pack['version'] == numbers[key], 'Wrong revision or version ' + key)
    # NF exports have integer metadata. Reject unsupported encodings instead of rewriting package bytes.
    body = {k: v for k, v in pack.items() if k != 'digest'}
    payload = json.dumps(body, sort_keys=True, ensure_ascii=False, separators=(',', ':'), allow_nan=False)
    check(hashlib.sha256(payload.encode()).hexdigest() == pack['digest'], 'Atlas digest mismatch ' + key)
    check(pack['roots'] and pack['members'], 'Empty ' + key)
    pkg = read(ROOT / 'Assets' / FOLDERS[key] / 'package.json')
    required = {k: v for k, v in pkg.get('dependencies', {}).items() if k.startswith(PREFIX)}
    deps = pack.get('dependencies', [])
    check({d['component']: d['version'] for d in deps if d['required']} == required,
          'Knowledge and UPM dependencies differ ' + key)
    for d in deps:
        check(d['component'].startswith(PREFIX) and d['revision'] == revision and
              numbers[d['component'][len(PREFIX):]] == d['version'], 'Stale target ' + d['component'])
    for item in pack['members']:
        data = item['data']
        check(item['kind'] == 'knowledge' and data['category'] not in ('B', 'P') and
              not data['attachments'] and not data['records'], 'Internal material in ' + key)


def products(packs, revision, numbers):
    tags = {k: f'{k}-v{v}' for k, v in numbers.items()}
    index, files, owners = {}, {}, {}
    for key, pack in packs.items():
        check_pack(pack, key, revision, numbers)
        check(pack['origin'] == packs['core']['origin'], 'Inconsistent origin ' + key)
        path = knowledge_path(key)
        check((ROOT / path.parent.parent / 'index.md').is_file(), 'Missing documentation index ' + key)
        for item in pack['members']:
            check(item['id'] not in owners, 'Duplicate member ' + item['id'])
            owners[item['id']] = (key, item['at'])
        index[key] = dict(version=numbers[key], tag=tags[key], file=path.as_posix(), digest=pack['digest'],
                          complete=pack['complete'], pages=len(pack['members']),
                          references=sum(e['kind'] == 'ref' for e in pack['edges']))
    for key, pack in packs.items():
        allowed = {item['id'] for item in pack['members']}
        for dep in pack.get('dependencies', []):
            for t in dep['targets']:
                check(owners.get(t['id']) == (dep['component'][len(PREFIX):], t['at']),
                      'Missing dependency page ' + t['id'])
                allowed.add(t['id'])
        for e in pack['edges']:
            if e['kind'] == 'ref':
                check(e['dst'] in allowed and (not e.get('at') or e['at'] == owners[e['dst']][1]),
                      'Unresolved reference ' + e['position'])
    files['manifest.json'] = dict(release=tags['all'], revision=revision, packages=index)
    for label, roots in GROUPS.items():
        deps = GEN['generate'](roots, None, None)['dependencies']
        entries = []
        for name in deps:
            if name.startswith(PREFIX):
                key = name[len(PREFIX):]
                deps[name] = f'{ORIGIN}?path=/Assets/{FOLDERS[key]}#{tags[key]}'
                entries.append(dict(file='../../' + index[key]['file'], digest=index[key]['digest']))
        files['upm/' + label + '.json'] = dict(dependencies=deps)
        files['atlas/' + label + '.json'] = dict(install=[PREFIX + k for k in roots], packages=entries)
    return files


def materialize(exports=None):
    numbers = versions()
    revision = git('rev-parse', 'HEAD') if exports else read(ROOT / 'Release/manifest.json')['revision']
    check(re.fullmatch('[0-9a-f]{40}', revision), 'Expected a full source commit')
    check(git('merge-base', revision, 'HEAD') == revision, 'Source commit must be an ancestor')
    paths = {k: knowledge_path(k) for k in FOLDERS}
    changed = set(git('diff', '--name-only', revision, '--', 'Assets').splitlines())
    check(not changed.difference(p.as_posix() for p in paths.values()), 'Assets differ from source commit')
    packs, originals = {}, {}
    for k, path in paths.items():
        src = exports / path.name if exports else ROOT / path
        check(src.is_file() and not src.is_symlink(), 'Missing or linked ' + str(src))
        originals[k] = src.read_bytes()
        packs[k] = json.loads(originals[k])
    files = products(packs, revision, numbers)
    if exports:
        check(not git('status', '--porcelain', '--', 'Assets'), 'Commit source changes before staging')
        for k, path in paths.items():
            (ROOT / path).parent.mkdir(parents=True, exist_ok=True)
            (ROOT / path).write_bytes(originals[k])
        for name, obj in files.items():
            target = ROOT / 'Release' / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_text(json.dumps(obj, ensure_ascii=False, indent=2) + '\n', encoding='utf-8', newline='\n')
    for name, obj in files.items():
        check(read(ROOT / 'Release' / name) == obj, 'Stale ' + name)
    for key, path in paths.items():
        folder = ROOT / 'Assets' / FOLDERS[key]
        check(list(folder.rglob('*.atlas.json')) == [ROOT / path], 'Unexpected package files ' + key)
    for area in ('atlas', 'upm'):
        check({p.stem for p in (ROOT / 'Release' / area).glob('*.json')} == set(GROUPS), 'Unexpected plan')
    if not exports:
        check(not git('status', '--porcelain', '--', 'Assets', 'Release', 'Tools'), 'Uncommitted release changes')
        tracked = set(git('ls-tree', '-r', '--name-only', 'HEAD', 'Assets', 'Release').splitlines())
        check(all(p.as_posix() in tracked for p in paths.values()) and
              all('Release/' + p in tracked for p in files), 'Missing Git delivery files')
    print(files['manifest.json']['release'], revision, len(packs), 'packages,', len(GROUPS), 'plans')
    return files['manifest.json']


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--stage', type=Path, help='Directory of reviewed *.atlas.json files for HEAD')
    parser.add_argument('--tags', action='store_true', help='Require each local module tag to point at HEAD')
    options = parser.parse_args()
    if options.stage and options.tags:
        parser.error('Stage, commit, then verify tags separately')
    release = materialize(options.stage)
    if options.tags:
        for info in release['packages'].values():
            ref = 'refs/tags/' + info['tag']
            check(git('cat-file', '-t', ref) == 'tag' and git('rev-parse', ref + '^{}') == git('rev-parse', 'HEAD'),
                  'Unexpected tag ' + ref)
