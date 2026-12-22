"""Verify a snapshot of the local All, Inventory + GAS, or Content package closure."""
import argparse
import hashlib
import json
from pathlib import Path
import runpy
import shutil
import tempfile
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = runpy.run_path(str(ROOT / "Tools/generate-upm-manifest.py"))
GAS = runpy.run_path(str(ROOT / "Tools/verify-gas-contracts.py"))
TEST_PROCESS = GAS["TEST_PROCESS"]
READ = GAS["read"]
PREFIX = "com.nexusframework."
MODES = {"all": ["all"], "inventory-gas": ["inventory", "gas"], "content": ["content"]}


def stage(host, mode):
    luban = MANIFEST["LUBAN"]
    revision = READ(ROOT / "Packages/packages-lock.json")["dependencies"][luban]["hash"]
    cache = ROOT / "Library/PackageCache" / (luban + "@" + revision[:10])
    sources = MANIFEST["generate"](MODES[mode], None, cache)["dependencies"]
    if mode != "content":
        GAS["stage"](host, False)
        deps = READ(host / "Packages/manifest.json")["dependencies"]
    else:
        for name in ("Assets/Tests", "Packages", "ProjectSettings"):
            (host / name).mkdir(parents=True)
        shutil.copy(ROOT / "ProjectSettings/ProjectVersion.txt", host / "ProjectSettings")
        deps = {"com.unity.test-framework": "1.1.33"}
    for key, location in sources.items():
        if not location.startswith("file:"):
            raise ValueError("Expected a local input for " + key)
        package = Path(location[5:])
        if key not in deps:
            shutil.copytree(package, host / "Local" / key)
            deps[key] = "file:../Local/" + key
        if READ(host / "Local" / key / "package.json") != READ(package / "package.json"):
            raise ValueError("Package drift: " + key)
    (host / "Packages/manifest.json").write_text(json.dumps({"dependencies": deps}, indent=2), encoding="utf-8")
    tests = host / "Assets/Tests"
    if mode != "content":
        shutil.copytree(ROOT / "Assets/InventoryDemo", host / "Assets/InventoryDemo")
        for folder in ("Inventory/Production", "GasConfigOnboarding"):
            shutil.copytree(ROOT / "Assets/Tests" / folder, tests / folder)
    if mode == "all":
        for folder in ("Asset", "Localization", "LocalizationForConfig", "Presentation", "ContentIntegration"):
            shutil.copytree(ROOT / "Assets/Tests" / folder, tests / folder)
    if mode == "content":
        source = ROOT / "Assets/Tests/ContentPacks"
        shutil.copy(source / "LocalPackRuntimeTests.cs", tests)
        assembly = READ(source / "NexusFramework.ContentPacks.Tests.asmdef")
        assembly["references"] = ["NexusFramework.ContentPacks", "NexusFramework.ContentPacks.Sdk",
                                  "UnityEngine.TestRunner", "UnityEditor.TestRunner"]
        (tests / "NexusFramework.ContentPacks.Tests.asmdef").write_text(json.dumps(assembly), encoding="utf-8")
    files = {p.relative_to(host).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
             for p in sorted(host.rglob("*")) if p.is_file()}
    (host / "inputs.json").write_text(json.dumps(files, indent=2), encoding="utf-8")
    return set(sources)


def verify(host, mode, requested, xml):
    lock = READ(host / "Packages/packages-lock.json")["dependencies"]
    actual = {k for k in lock if k.startswith(PREFIX) or k == MANIFEST["LUBAN"]}
    if actual != requested or any(lock[key]["source"] != "local" for key in requested):
        raise RuntimeError("Unexpected package resolution: " + str(actual))
    scripts = host / "Library/ScriptAssemblies"
    owners = {"NexusFramework": "core", "NexusFramework.Config": "config", "NexusFramework.GAS": "gas",
              "NexusFramework.ECS": "ecs", "NexusFramework.GAS.Execution": "gas",
              "NexusFramework.Inventory": "inventory", "NexusFramework.Asset": "asset",
              "NexusFramework.Localization": "localization", "NexusFramework.Presentation": "presentation",
              "NexusFramework.Content.Integration": "content", "NexusFramework.ContentPacks": "content"}
    for name, key in owners.items():
        if (scripts / (name + ".dll")).exists() != (PREFIX + key in actual):
            raise RuntimeError("Unexpected assembly state: " + name)
    for name, wanted in [("NexusFramework.GAS.Config", mode != "content"),
                         ("NexusFramework.LocalizationForConfig", mode == "all"),
                         ("NexusFramework.Config.Addressables", False)]:
        if (scripts / (name + ".dll")).exists() != wanted:
            raise RuntimeError("Unexpected optional adapter: " + name)
    suite = ElementTree.parse(xml).getroot()
    tests = suite.findall(".//test-case")
    print({key: suite.get(key) for key in ("result", "total", "passed", "failed", "skipped")})
    passed = [t.get("fullname") for t in tests if t.get("result") == "Passed"]
    skipped = {t.get("name") for t in tests if t.get("result") == "Skipped"}
    if mode == "content":
        required = ["LocalPackRuntimeTests."]
        expected_skips = set()
    else:
        required = ["InventoryDemoTests.ReservedUseWaitsForSuccessAndDoesNotRepeatHealing",
                    "InventoryServiceTests.", "GasConfigOnboardingTests.", "ProductionGASRegressionTests.",
                    "InstantApplyStartsOneCueBeforeTheInstanceMarkerIsRemoved", "RegisteredSystemTests."]
        expected_skips = {"InventoryLoadBaseline", "BattleComparison"}
    if mode == "all":
        required += ["AssetServiceTests.", "LocalizationCatalogTests.", "WideTableAdapterTests.",
                     "PresentationTests.", "ContentOwnershipTests."]
    if (suite.get("result") != "Passed" or skipped != expected_skips or
            len(tests) != len(passed) + len(skipped) or
            any(not any(group in name for name in passed) for group in required)):
        raise RuntimeError("Failed or incomplete run: " + str(skipped))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=MODES)
    parser.add_argument("--unity", type=Path, required=True)
    parser.add_argument("--timeout", type=int, default=TEST_PROCESS["DEFAULT_TIMEOUT"],
                        help="Total seconds per Unity process, including exit (default %(default)s)")
    args = parser.parse_args()
    root = ROOT / "TestResults/AllContracts"
    root.mkdir(parents=True, exist_ok=True)
    host = Path(tempfile.mkdtemp(dir=root, prefix=args.mode + "-"))
    print("Host", host, flush=True)
    requested = stage(host, args.mode)
    xml = host / "results.xml"
    cmd = [str(args.unity.resolve()), "-batchmode", "-nographics", "-job-worker-count", "2",
           "-projectPath", str(host), "-runTests", "-testPlatform", "EditMode",
           "-testResults", str(xml), "-logFile", str(host / "tests.log")]
    state = {"command": cmd, "requested": sorted(requested)}
    try:
        TEST_PROCESS["run_unity"](cmd, xml, state, args.timeout)
    finally:
        (host / "status.json").write_text(json.dumps(state, indent=2), encoding="utf-8")
    print("Unity exit", state["exit"])
    verify(host, args.mode, requested, xml)
    if state["exit"] != 0:
        raise RuntimeError("Unity exit failure")


if __name__ == "__main__":
    main()
