"""Stage an independent EditMode host with the chosen local UPM packages."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
CASES = {
    "asset": (["Asset"], ["Asset"]),
    "presentation": (["Presentation"], ["Presentation"]),
    "localization": (["Localization"], ["Localization"]),
    "wide": (["Config", "Localization"], ["Localization", "LocalizationForConfig"]),
    "integration": (["Asset", "Config", "Localization", "Content"], ["ContentIntegration"]),
}


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def stage(host, key):
    packages, tests = CASES[key]
    for folder in ("ProjectSettings", "Packages", "Assets/Tests"):
        (host / folder).mkdir(parents=True)
    shutil.copy(ROOT / "ProjectSettings/ProjectVersion.txt", host / "ProjectSettings")
    deps = {"com.unity.test-framework": "1.1.33"}
    sources = [ROOT / "Assets" / "NexusFramework"]
    sources.extend(ROOT / "Assets" / ("NexusFramework." + name) for name in packages)
    if "Config" in packages:
        luban = "com.code-philosophy.luban"
        revision = read(ROOT / "Packages/packages-lock.json")["dependencies"][luban]["hash"]
        sources.append(ROOT / "Library/PackageCache" / (luban + "@" + revision[:10]))
    for source in sources:
        name = read(source / "package.json")["name"]
        shutil.copytree(source, host / "Local" / name)
        deps[name] = "file:../Local/" + name
    (host / "Packages/manifest.json").write_text(json.dumps({"dependencies": deps}), encoding="utf-8")
    for name in tests:
        shutil.copytree(ROOT / "Assets/Tests" / name, host / "Assets/Tests" / name)
    return {pkg for pkg in deps if pkg.startswith("com.nexusframework.")}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("suite", choices=CASES)
    parser.add_argument("--unity", required=True, type=Path)
    parser.add_argument("--timeout", type=int, default=300)
    args = parser.parse_args()
    root = ROOT / "TestResults/OptionalContracts"
    root.mkdir(parents=True, exist_ok=True)
    host = Path(tempfile.mkdtemp(dir=root, prefix=args.suite + "-"))
    print("Host:", host, flush=True)
    requested = stage(host, args.suite)
    xml = host / "results.xml"
    log = host / "tests.log"
    command = [str(args.unity), "-batchmode", "-nographics", "-job-worker-count", "2",
               "-projectPath", str(host), "-runTests", "-testPlatform", "EditMode",
               "-testResults", str(xml), "-logFile", str(log)]
    state = {"command": command, "exit": None, "timeout": False}
    try:
        proc = subprocess.run(command, timeout=args.timeout, check=False)
        state["exit"] = proc.returncode
    except subprocess.TimeoutExpired:
        state["timeout"] = True
        raise
    finally:
        (host / "status.json").write_text(json.dumps(state, indent=2), encoding="utf-8")
    print("Unity exit", proc.returncode)
    if not xml.exists():
        errors = [line for line in log.read_text(encoding="utf-8", errors="replace").splitlines() if "error CS" in line]
        print("\n".join(errors[:6]))
        raise RuntimeError("No results.xml. See " + str(log))
    result = ElementTree.parse(xml).getroot()
    print({k: result.get(k) for k in ("result", "total", "passed", "failed", "skipped")})
    for case in result.findall(".//test-case[@result='Failed']")[:5]:
        print(case.get("fullname"), (case.findtext("failure/message") or "")[:170])
    proc.check_returncode()
    resolved = read(host / "Packages/packages-lock.json")["dependencies"]
    if {pkg for pkg in resolved if pkg.startswith("com.nexusframework.")} != requested:
        raise RuntimeError("Unexpected package resolution")
    cases = result.findall(".//test-case")
    if not cases or result.get("result") != "Passed" or any(case.get("result") != "Passed" for case in cases):
        raise RuntimeError("Failed or incomplete suite")
    for folder in CASES[args.suite][1]:
        if not any(("." + folder + ".") in case.get("fullname", "") for case in cases):
            raise RuntimeError("No tests from " + folder)


if __name__ == "__main__":
    main()
