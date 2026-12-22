"""Run local package contracts in a new project. Pass --ecs-only to exclude GAS entirely."""
import argparse
import json
from pathlib import Path
import runpy
import shutil
import tempfile
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
TEST_PROCESS = runpy.run_path(str(ROOT / "Tools/unity_test_process.py"))


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def stage(host, ecs_only):
    for folder in ("ProjectSettings", "Packages", "Assets/Tests"):
        (host / folder).mkdir(parents=True)
    shutil.copy(ROOT / "ProjectSettings/ProjectVersion.txt", host / "ProjectSettings")
    packages = ["NexusFramework", "NexusFramework.ECS"]
    tests = ["ECSCarrier", "ECSExternalHost"]
    if not ecs_only:
        packages.append("NexusFramework.GAS")
        tests.append("GASExecution")
    deps = {"com.unity.test-framework": "1.1.33", "com.unity.burst": "1.8.21"}
    for name in packages:
        source = ROOT / "Assets" / name
        key = read(source / "package.json")["name"]
        shutil.copytree(source, host / "Local" / key)
        deps[key] = "file:../Local/" + key
    (host / "Packages/manifest.json").write_text(json.dumps({"dependencies": deps}), encoding="utf-8")
    suite = ROOT / "Assets/Tests"
    for name in tests:
        shutil.copytree(suite / name, host / "Assets/Tests" / name)
    if not ecs_only:
        assembly = read(suite / "Tests.asmdef")
        assembly["references"] = [ref for ref in assembly["references"] if ref not in ("Luban.Runtime", "Demo")]
        (host / "Assets/Tests/Tests.asmdef").write_text(json.dumps(assembly), encoding="utf-8")
        for script in (suite / "Runtime").glob("ProductionGASRegressionTests*.cs"):
            shutil.copy(script, host / "Assets/Tests")
    return {key for key in deps if key.startswith("com.nexusframework.")}


def check(host, requested, result, ecs_only):
    actual = read(host / "Packages/packages-lock.json")["dependencies"]
    if {key for key in actual if key.startswith("com.nexusframework.")} != requested:
        raise RuntimeError("Unexpected NexusFramework package resolution")
    suite = ElementTree.parse(result).getroot()
    print({key: suite.get(key) for key in ("result", "total", "passed", "failed", "skipped")})
    for case in suite.findall(".//test-case[@result='Failed']")[:6]:
        print(case.get("fullname"), (case.findtext("failure/message") or "")[:200])
    cases = suite.findall(".//test-case")
    names = {case.get("fullname", "") for case in cases}
    expected = ["ECSFrameTests.", "RegisteredSystemTests."]
    if not ecs_only:
        expected += ["BattleRuntimeTests.", "ProductionGASRegressionTests.TimelineReplayPaysAndHitsOnceAtTaskFrame",
                     "ProductionGASRegressionTests.TwoGrantsOfTheSameCodeSeeTheAlreadyPaidCost",
                     "ProductionGASRegressionTests.InstantApplyStartsOneCueBeforeTheInstanceMarkerIsRemoved",
                     "ProductionGASRegressionTests.ElapsedTimePreservesStepsRemainderAndCostAcrossLongAndShortFrames"]
    for name in expected:
        if not any(name in method for method in names):
            raise RuntimeError("Missing test group " + name)
    if suite.get("result") != "Passed" or any(c.get("result") != "Passed" for c in cases):
        raise RuntimeError("Suite failed or incomplete")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--unity", required=True, type=Path)
    parser.add_argument("--ecs-only", action="store_true")
    parser.add_argument("--timeout", type=int, default=TEST_PROCESS["DEFAULT_TIMEOUT"],
                        help="Total seconds per Unity process, including exit (default %(default)s)")
    args = parser.parse_args()
    dest = ROOT / "TestResults/GasContracts"
    dest.mkdir(exist_ok=True, parents=True)
    host = Path(tempfile.mkdtemp(dir=dest, prefix="ecs-" if args.ecs_only else "gas-"))
    print("Host:", host, flush=True)
    requested = stage(host, args.ecs_only)
    result, log = host / "results.xml", host / "tests.log"
    command = [str(args.unity), "-batchmode", "-nographics", "-job-worker-count", "2",
               "-projectPath", str(host), "-runTests", "-testPlatform", "EditMode",
               "-testResults", str(result), "-logFile", str(log)]
    status = {"command": command}
    try:
        run = TEST_PROCESS["run_unity"](command, result, status, args.timeout)
    finally:
        (host / "status.json").write_text(json.dumps(status, indent=2), encoding="utf-8")
    print("Unity exit", run.returncode)
    if not result.exists():
        errors = [s for s in log.read_text(encoding="utf-8", errors="replace").splitlines() if "error CS" in s]
        print("\n".join(errors[:6]))
        raise RuntimeError("No results.xml. See " + str(log))
    check(host, requested, result, args.ecs_only)
    run.check_returncode()


if __name__ == "__main__":
    main()
