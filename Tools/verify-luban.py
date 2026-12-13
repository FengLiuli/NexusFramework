"""R005 Windows probe: python -I Tools/verify-luban.py [Luban package directory]"""
import hashlib
import json
import os
import re
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from threading import Timer
import zipfile

ROOT = Path(__file__).resolve().parents[1]
TABLE = Path('Assets/Demo/Table')
GAS = Path('Assets/Demo/Emberheart/GAS')
CODE = GAS / 'TableClass'
DATA = Path('Assets/Demo/DataGenerated/Luban/Json/GAS')
BRIDGE = GAS / 'Generated/LubanConfigLoader.cs'
GEN = Path('Assets/NexusFramework.GAS/Editor/CodeGen')


def check(condition, message):
    if not condition:
        raise RuntimeError(message)


def run(cwd, *args, expected=0):
    p = subprocess.run(args, cwd=cwd, stdin=subprocess.DEVNULL, capture_output=True, timeout=90)
    check(p.returncode == expected, f'{args}: exit {p.returncode}: {(p.stdout + p.stderr)[-2000:]!r}')
    return p.stdout


def generate_bridge(root, package):
    host = root / 'host'
    host.mkdir()
    for name in ['BeanBase.cs', 'ByteBuf.cs', 'StringUtil.cs', 'SimpleJSON.cs']:
        source, = package.rglob(name)
        shutil.copyfile(source, host / name)
    for name in ['IndentedWriter.cs', 'LubanConfigLoaderGenerator.cs']:
        shutil.copyfile(root / GEN / name, host / name)
    shutil.copytree(root / CODE, host / 'tables')
    (host / 'NuGet.Config').write_text('<configuration><packageSources><clear/></packageSources></configuration>')
    (host / 'Host.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><AllowUnsafeBlocks>true</AllowUnsafeBlocks><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
</Project>''')
    # 只替代编辑器接口，不替代生成器和本轮表类。
    (host / 'Program.cs').write_text('''NexusFramework.GAS.Editor.LubanConfigLoaderGenerator.Generate();
namespace UnityEditor {
    class MenuItem(string path) : System.Attribute {}
    static class AssetDatabase { public static void Refresh() {} }
}
namespace UnityEngine {
    static class Debug { public static void Log(object message) => System.Console.WriteLine(message); }
}
namespace NexusFramework.GAS.Editor {
    class GASSettingAsset {
        public static GASSettingAsset LoadOrCreate() => new();
        public string GetLubanConfigLoaderOutputPath() => "../Assets/Demo/Emberheart/GAS/Generated/LubanConfigLoader.cs";
    }
}''')
    run(host, 'dotnet', 'build', '--disable-build-servers', '-v:q')
    run(host, 'dotnet', 'bin/Debug/net10.0/Host.dll')
    check(b'cfg.Tables' in (root / BRIDGE).read_bytes(), 'Missing bridge')


def check_mcp(root, conf, results):
    env = dict(os.environ, LUBAN_AGENT_DLL=str(root / 'Tools/Luban.Agent/Luban.Agent.dll'),
               LUBAN_DLL=str(root / 'Tools/Luban/Luban.dll'))
    env.pop('LUBAN_DOC', None)
    with subprocess.Popen(['dotnet', root / 'Tools/Luban.Mcp/Luban.Mcp.dll'], cwd=root,
                          env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE) as server:
        def request(method, params, index=None):
            msg = dict(jsonrpc='2.0', method=method, params=params)
            if index is not None:
                msg['id'] = index
            server.stdin.write((json.dumps(msg) + '\n').encode())
            server.stdin.flush()
            if index is not None:
                for line in server.stdout:
                    reply = json.loads(line)
                    if reply.get('id') == index:
                        check('result' in reply, reply)
                        return reply['result']
                raise RuntimeError('MCP closed stdout')

        timeout = Timer(90, server.kill)
        timeout.start()
        try:
            request('initialize', dict(protocolVersion='2024-11-05', capabilities={},
                                       clientInfo=dict(name='r005', version='1')), 1)
            request('notifications/initialized', {})
            for i, mode in enumerate(['list-tables', 'describe', 'validate'], 2):
                args = dict(conf=str(conf), target='client')
                if mode == 'describe':
                    args['name'] = 'exgas.Tbasc'
                response = request('tools/call', dict(name=mode.replace('-', '_'), arguments=args), i)
                text = response['content'][0]['text']
                payload = json.loads(text)
                check(not response.get('isError') and payload['ok'] and payload['report'] == results[mode], text[:350])
        finally:
            timeout.cancel()
            server.stdin.close()
            try:
                server.wait(timeout=5)
            except subprocess.TimeoutExpired:
                server.kill()


def bad_cell(conf, agent):
    path = conf.parent / 'Datas/#exgas.asc.xlsx'
    sheet = 'xl/worksheets/sheet1.xml'
    with zipfile.ZipFile(path) as book:
        files = {n: book.read(n) for n in book.namelist()}
    files[sheet], count = re.subn(rb'<c r="E4"[^>]*><v>\d+</v></c>',
                                  b'<c r="E4" t="inlineStr"><is><t>BAD_LEVEL</t></is></c>', files[sheet])
    check(count == 1, 'Demo E4 fixture changed')
    with zipfile.ZipFile(path, 'w') as book:
        for name, content in files.items():
            book.writestr(name, content)
    report = agent('validate', expected=1)
    error = report['errors'][0]
    check(report['ok'] is False and error['code'] == 'error.data.parse_failed'
          and error['file'].endswith(path.name) and '[E4]' in error['location']
          and 'BAD_LEVEL' in error['message'] and error['fieldPath'] == '{exgas.asc}.Level', report)
    print(error['code'], path.name, 'E4', error['fieldPath'])


def outputs(root):
    files = [root / BRIDGE, *(root / CODE).rglob('*.cs'), *(root / DATA).rglob('*.json')]
    return {p.relative_to(root): p.read_bytes() for p in files}


def probe(root, package):
    print('Testing', root, flush=True)
    paths = run(ROOT, 'git', 'ls-files', '-z', TABLE, 'Tools/Luban', 'Tools/Luban.Agent', 'Tools/Luban.Mcp',
                GEN / 'IndentedWriter.cs', GEN / 'LubanConfigLoaderGenerator.cs').decode().split('\0')
    for path in filter(None, paths):
        (root / path).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / path, root / path)
    conf = root / TABLE / 'luban.conf'

    def agent(mode, expected=0):
        extra = ['--name', 'exgas.Tbasc'] if mode == 'describe' else []
        obj = json.loads(run(root, 'dotnet', 'Tools/Luban.Agent/Luban.Agent.dll', mode,
                             '--conf', conf, '-t', 'client', *extra, expected=expected))
        check(obj['exitCode'] == expected and obj['ok'] == (expected == 0), obj)
        return obj

    results = {m: agent(m) for m in ['capabilities', 'validate', 'list-tables', 'schema', 'describe']}
    schema = results['schema']['result']
    tables = schema['tables']
    check(schema['version'] == 2 and schema['target'] == 'client' and len(tables) == 10
          and len(schema['beans']) == 79 and results['validate']['result']['validated'], 'Unexpected schema')
    check(results['describe']['result']['table'] in tables and
          {t['fullName'] for t in tables} == {t['fullName'] for t in results['list-tables']['result']}
          and all((conf.parent / t['source']['file']).is_file() for t in tables), 'Table source mismatch')
    run(root, 'cmd', '/d', '/c', r'Assets\Demo\Table\gen.bat')
    generate_bridge(root, package)
    files = outputs(root)
    check(len(files) == 101 and {p.stem for p in files if p.suffix == '.json'} ==
          {t['outputDataFile'] for t in tables}, 'Generated manifest mismatch')
    for path, content in files.items():
        if path.suffix == '.json':
            json.loads(content)
    print('Bridge bytes:', len(files[BRIDGE]), 'Schema SHA256:', hashlib.sha256(
        json.dumps(schema, sort_keys=True, separators=(',', ':')).encode()).hexdigest(), flush=True)
    check_mcp(root, conf, results)
    bad_cell(conf, agent)
    return results, files


if __name__ == '__main__':
    if len(sys.argv) == 2:
        package = Path(sys.argv[1]).resolve()
    else:
        package, = (ROOT / 'Library/PackageCache').glob('com.code-philosophy.luban@*')
    with tempfile.TemporaryDirectory(prefix='r005-') as folder:
        first = probe(Path(folder) / 'A', package)
        second = probe(Path(folder) / 'nested path' / 'copy B', package)
        check(first == second, 'Cross-path query or output mismatch')
        reference = outputs(ROOT)
        files = first[1]
        check(files.keys() == reference.keys(), files.keys() ^ reference.keys())
        changed = [p for p in files if files[p] != reference[p]]
        print('Cross-path PASS. Checkout byte differences:', len(changed), [p.name for p in changed[:5]])
        drift = [p for p in changed if files[p].replace(b'\r\n', b'\n') != reference[p].replace(b'\r\n', b'\n')]
        for path in drift:
            print(path.name, 'generated/checkout bytes:', len(files[path]), len(reference[path]))
            if path.suffix == '.json':
                current, saved = json.loads(files[path]), json.loads(reference[path])
                print('Rows:', len(current), len(saved), 'JSON equal:', current == saved)
        if drift:
            sys.exit('Checkout content differs beyond CRLF')
        print('PASS: checkout matches after CRLF normalization')
