"""Run the demo's real generated battle bridge in an isolated Unity project."""
import argparse
import hashlib
import json
from pathlib import Path
import runpy
import shutil
import subprocess
import tempfile
import time
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
GAS = runpy.run_path(str(ROOT / "Tools/verify-gas-contracts.py"))
READ = GAS["read"]
LUBAN = "com.code-philosophy.luban"


def stage(host):
    GAS["stage"](host, False)
    revision = READ(ROOT / "Packages/packages-lock.json")["dependencies"][LUBAN]["hash"]
    source = ROOT / "Library/PackageCache" / (LUBAN + "@" + revision[:10])
    shutil.copytree(source, host / "Local" / LUBAN, ignore=shutil.ignore_patterns(".git"))
    manifest = host / "Packages/manifest.json"
    config = READ(manifest)
    config["dependencies"].update({LUBAN: "file:../Local/" + LUBAN, "com.unity.ugui": "1.0.0"})
    manifest.write_text(json.dumps(config), encoding="utf-8")
    shutil.copytree(ROOT / "Assets/Demo", host / "Assets/Demo")
    shutil.copytree(ROOT / "Tools/Luban", host / "Tools/Luban")
    shutil.copyfile(ROOT / "Assets/Tests/Tests.asmdef", host / "Assets/Tests/Tests.asmdef")
    for file in ("EmberheartDemoRegressionTests.cs", "RequiredBattleTablesTests.cs"):
        shutil.copy(ROOT / "Assets/Tests/Runtime" / file, host / "Assets/Tests")
    files = {p.relative_to(host).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
             for p in sorted(host.rglob("*")) if p.is_file()}
    (host / "inputs.json").write_text(json.dumps(files, indent=2), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--unity", required=True, type=Path)
    parser.add_argument("--timeout", type=int, default=390)
    args = parser.parse_args()
    parent = ROOT / "TestResults/Emberheart"
    parent.mkdir(parents=True, exist_ok=True)
    host = Path(tempfile.mkdtemp(dir=parent, prefix="tables-"))
    print("Host", host, flush=True)
    stage(host)
    tests = "NexusFramework.GAS.Tests.Runtime."
    selection = tests + "RequiredBattleTablesTests;" + tests + "EmberheartDemoRegressionTests.TableAscGrantsMovementAndPublishesConfiguredState"
    result = host / "results.xml"
    command = [str(args.unity.resolve()), "-batchmode", "-nographics", "-job-worker-count", "1",
               "-projectPath", str(host), "-runTests", "-testPlatform", "EditMode", "-testFilter", selection,
               "-testResults", str(result), "-logFile", str(host / "tests.log")]
    state = dict(command=command, exit=None)
    start = time.monotonic()
    try:
        state["exit"] = subprocess.run(command, timeout=args.timeout).returncode
    finally:
        state["seconds"] = time.monotonic() - start
        (host / "status.json").write_text(json.dumps(state, indent=2), encoding="utf-8")
    cases = ElementTree.parse(result).findall(".//test-case")
    print("Editor exit", state["exit"], "cases", len(cases))
    if state["exit"] != 0 or len(cases) != 5 or any(c.get("result") != "Passed" for c in cases):
        raise RuntimeError("Failed or incomplete required tables run")


if __name__ == "__main__":
    main()
