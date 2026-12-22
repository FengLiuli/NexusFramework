"""Run the same source/target contribution tests with exactly one host profile."""
import argparse
import hashlib
import json
from pathlib import Path
import runpy
import subprocess
import tempfile
import time
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
OPTIONAL = runpy.run_path(str(ROOT / "Tools/verify-optional-upm.py"))
PROFILES = {"core": [], "config": ["Config"], "ecs": ["ECS"], "gas": ["ECS", "GAS"]}


def stage(host, profile, lock=None):
    packages = PROFILES[profile]
    OPTIONAL["CASES"][profile] = (packages, [])
    requested = OPTIONAL["stage"](host, profile)
    read = OPTIONAL["read"]
    manifest = host / "Packages/manifest.json"
    deps = read(manifest)["dependencies"]
    if "ECS" in packages:
        deps["com.unity.burst"] = "1.8.21"
        manifest.write_text(json.dumps({"dependencies": deps}), encoding="utf-8")
    if lock:
        existing = read(lock)["dependencies"]
        if {k for k in existing if k.startswith("com.nexusframework.")} != requested:
            raise ValueError("Lock must come from the same host profile")
        for key in deps:
            if key not in existing:
                raise ValueError("Missing previous input " + key)
            if deps[key].startswith("file:"):
                if existing[key]["source"] != "local":
                    raise ValueError("Expected a local package " + key)
                existing[key]["version"] = deps[key]
        (host / "Packages/packages-lock.json").write_text(json.dumps({"dependencies": existing}), encoding="utf-8")
    refs = ["NexusFramework", "UnityEngine.TestRunner", "UnityEditor.TestRunner"]
    defines = []
    if "Config" in packages:
        defines.append("NF_TABLES")
        refs.append("NexusFramework.Config")
    if "ECS" in packages:
        defines.append("NF_FRAME")
        refs += ["NexusFramework.ECS", "Unity.Entities", "Unity.Collections"]
    if "GAS" in packages:
        defines.append("NF_BATTLE")
        refs += ["NexusFramework.GAS", "NexusFramework.GAS.Execution"]
    source = ROOT / "Tools/CrossHost/ProjectionTests.cs"
    target = host / "Assets/Tests"
    (target / source.name).write_text("".join("#define " + d + "\n" for d in defines) +
                                      source.read_text(encoding="utf-8"), encoding="utf-8")
    assembly = dict(name="CrossHost.Tests", references=refs, includePlatforms=["Editor"],
                    overrideReferences=True, precompiledReferences=["nunit.framework.dll"],
                    defineConstraints=["UNITY_INCLUDE_TESTS"], autoReferenced=False)
    (target / "CrossHost.Tests.asmdef").write_text(json.dumps(assembly), encoding="utf-8")
    return requested, hashlib.sha256(source.read_bytes()).hexdigest()


def verify(host, requested, batch):
    deps = OPTIONAL["read"](host / "Packages/packages-lock.json")["dependencies"]
    if {k for k in deps if k.startswith("com.nexusframework.")} != requested:
        raise RuntimeError("Unexpected packages")
    tests = ElementTree.parse(host / (batch + ".xml")).findall(".//test-case")
    if len(tests) != 3 or any(t.get("result") != "Passed" for t in tests):
        raise RuntimeError("Invalid projection run")
    lines = (host / ("tests.log" if batch == "results" else batch + ".log")).read_text(encoding="utf-8", errors="replace").splitlines()
    rows = sorted(line for line in lines if line.startswith("NF_CROSS "))
    if rows != ["NF_CROSS Automatic 250,300,300,200", "NF_CROSS Capture 250,250,250,200",
                "NF_CROSS Dynamic 250,250,300,200"]:
        raise RuntimeError("Unexpected projections: " + repr(rows))
    print(rows)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("profile", choices=PROFILES)
    parser.add_argument("--lock", type=Path, help="Optional matching UPM resolution from an earlier profile")
    parser.add_argument("--unity", type=Path, required=True)
    parser.add_argument("--timeout", type=int, default=360)
    args = parser.parse_args()
    out = ROOT / "TestResults/CrossHost"
    out.mkdir(parents=True, exist_ok=True)
    host = Path(tempfile.mkdtemp(dir=out, prefix=args.profile + "-"))
    print("Host", host, flush=True)
    requested, digest = stage(host, args.profile, args.lock)
    cmd = [str(args.unity.resolve()), "-batchmode", "-nographics", "-job-worker-count", "2",
           "-projectPath", str(host), "-runTests", "-testPlatform", "EditMode",
           "-testResults", str(host / "results.xml"), "-logFile", str(host / "tests.log")]
    state = {"command": cmd, "exit": None, "source": digest, "requested": sorted(requested)}
    start = time.monotonic()
    try:
        state["exit"] = subprocess.run(cmd, timeout=args.timeout, check=False).returncode
    finally:
        state["seconds"] = round(time.monotonic() - start, 2)
        (host / "status.json").write_text(json.dumps(state, indent=2), encoding="utf-8")
    print("Unity exit", state["exit"])
    verify(host, requested, "results")
    if state["exit"] != 0:
        raise RuntimeError("Nonzero exit")


if __name__ == "__main__":
    main()
