"""Verify the same local package snapshot in EditMode and a Windows Mono Player."""
import argparse
import hashlib
import json
from pathlib import Path
import runpy
import shutil
import subprocess
import tempfile
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
STAGING = runpy.run_path(str(ROOT / "Tools/verify-optional-upm.py"))
STAGING["CASES"]["content"] = (["Asset", "Localization", "Content", "Config"], ["ContentPacks"])


def snapshot(host):
    sources = [host / "Local", host / "Assets/ConfigDemo", host / "Assets/Tests/ContentPacks"]
    return {p.relative_to(host).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
            for folder in sources for p in sorted(folder.rglob("*")) if p.is_file() and p.suffix != ".meta"}


def run(host, phase, command, timeout):
    status = {"command": list(map(str, command)), "exit": None, "timeout": False}
    print(phase, flush=True)
    try:
        proc = subprocess.run(command, cwd=host, timeout=timeout, check=False)
        status["exit"] = proc.returncode
    except subprocess.TimeoutExpired:
        status["timeout"] = True
        raise
    finally:
        (host / (phase + ".json")).write_text(json.dumps(status, indent=2), encoding="utf-8")
    print(phase, "exit", proc.returncode, flush=True)
    proc.check_returncode()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--unity", type=Path, required=True)
    parser.add_argument("--timeout", type=int, default=420)
    args = parser.parse_args()
    parent = ROOT / "TestResults/ContentContracts"
    parent.mkdir(parents=True, exist_ok=True)
    host = Path(tempfile.mkdtemp(dir=parent, prefix="local-"))
    print("Host:", host, flush=True)
    expected = STAGING["stage"](host, "content")
    demo = host / "Assets/ConfigDemo"
    shutil.copytree(ROOT / "Assets/ConfigDemo", demo)
    manifest = host / "Packages/manifest.json"
    data = STAGING["read"](manifest)
    data["dependencies"]["com.unity.modules.imgui"] = "1.0.0"
    manifest.write_text(json.dumps(data), encoding="utf-8")
    scripts = ROOT / "Tools/ContentContracts"
    editor, probe = host / "Assets/Editor", host / "Assets/Probe"
    editor.mkdir()
    probe.mkdir()
    shutil.copy(scripts / "Build.cs", editor)
    shutil.copy(scripts / "ContentProbe.cs", probe)
    refs = ["NexusFramework", "NexusFramework.Config", "NexusFramework.Config.Demo", "Luban.Runtime",
            "NexusFramework.ContentPacks", "NexusFramework.ContentPacks.Sdk", "NexusFramework.Localization"]
    (probe / "ContentProbe.asmdef").write_text(json.dumps({"name": "ContentProbe", "references": refs}), encoding="utf-8")
    shutil.copytree(demo / "LocalContentData", host / "Assets/StreamingAssets/ContentProbe")
    before = snapshot(host)
    (host / "sources.json").write_text(json.dumps(before, indent=2), encoding="utf-8")
    cmd = [args.unity.resolve(), "-batchmode", "-nographics", "-job-worker-count", "2", "-projectPath", host]
    report = host / "results.xml"
    run(host, "tests", cmd + ["-runTests", "-testPlatform", "EditMode", "-testResults", report,
                               "-logFile", host / "tests.log"], args.timeout)
    suite = ElementTree.parse(report).getroot()
    passed = [c.get("name") for c in suite.findall(".//test-case[@result='Passed']")]
    print("passed", len(passed), "skipped", suite.get("skipped"), flush=True)
    if (suite.get("result") != "Passed" or "DuplicateJsonMembersAbortTheBatchAndRestoreOriginalSourceOrder" not in passed
            or not any(name.startswith("ResourceFailureReleasesFirstFile") for name in passed)):
        raise RuntimeError("Missing content settings or rollback regression")
    deps = STAGING["read"](host / "Packages/packages-lock.json")["dependencies"]
    if {k for k in deps if k.startswith("com.nexusframework.")} != expected:
        raise RuntimeError("Unexpected package resolution")
    run(host, "build", cmd + ["-quit", "-executeMethod", "ContentContractBuild.Build",
                               "-logFile", host / "build.log"], args.timeout)
    if "NF_CONTENT_BUILD_OK Mono2x" not in (host / "build.log").read_text(encoding="utf-8", errors="replace"):
        raise RuntimeError("Missing Windows Mono build marker")
    run(host, "player", [host / "Player/ContentProbe.exe", "-batchmode", "-nographics",
                          "-logFile", host / "player.log"], 90)
    if "NF_CONTENT_PLAYER_OK" not in (host / "player.log").read_text(encoding="utf-8", errors="replace"):
        raise RuntimeError("Missing Player assertions")
    if snapshot(host) != before:
        raise RuntimeError("Input changed during verification")
    print("NF_CONTENT_CONTRACT_PASS")


if __name__ == "__main__":
    main()
