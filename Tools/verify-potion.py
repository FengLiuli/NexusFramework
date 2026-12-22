"""Verify one potion through four local UPM profiles in separate Unity projects."""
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
OPTIONAL = runpy.run_path(str(ROOT / "Tools/verify-optional-upm.py"))
ALL = runpy.run_path(str(ROOT / "Tools/verify-all-upm.py"))
READ = ALL["READ"]
PROFILES = ("book", "inventory", "battle", "all")


def stage(host, profile):
    tests = host / "Assets/Tests"
    if profile in ("book", "inventory"):
        names = ["Config"] if profile == "book" else ["Config", "Inventory"]
        OPTIONAL["CASES"][profile] = (names, [])
        packages = OPTIONAL["stage"](host, profile)
        for item in ("Generated", "Resources"):
            shutil.copytree(ROOT / "Assets/InventoryDemo" / item, tests / item)
        asm = READ(ROOT / "Assets/Tests/Inventory/Production/NexusFramework.Inventory.Production.Tests.asmdef")
        asm["name"] = "NexusFramework.PotionBook.Tests"
        asm["references"] = ["NexusFramework", "Luban.Runtime", "UnityEngine.TestRunner", "UnityEditor.TestRunner"]
        asm["references"].extend("NexusFramework." + key for key in names)
        (tests / "Book.asmdef").write_text(json.dumps(asm), encoding="utf-8")
        define = "#define NF_INVENTORY\n" if profile == "inventory" else ""
        src = ROOT / "Tools/Potion/BookTests.cs"
        (tests / src.name).write_text(define + src.read_text(encoding="utf-8"), encoding="utf-8")
    else:
        packages = ALL["stage"](host, "all" if profile == "all" else "inventory-gas")
        if profile == "all":
            shutil.copytree(ROOT / "Assets/Tests/Potion", tests / "Potion")
    sources = {p.relative_to(host).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
               for p in sorted(host.rglob("*")) if p.is_file() and p.suffix in (".cs", ".json", ".asmdef")}
    (host / "potion-inputs.json").write_text(json.dumps(sources, indent=2), encoding="utf-8")
    return {p for p in packages if p.startswith("com.nexusframework.")}


def verify(host, profile, requested, result):
    lock = READ(host / "Packages/packages-lock.json")["dependencies"]
    actual = {k for k in lock if k.startswith("com.nexusframework.")}
    if actual != requested or any(lock[k]["source"] != "local" for k in requested):
        raise ValueError("Unexpected package closure")
    for module in ("Inventory", "GAS", "ECS", "Presentation", "Localization", "Asset", "ContentPacks"):
        name = "content" if module == "ContentPacks" else module.lower()
        present = "com.nexusframework." + name in actual
        if (host / "Library/ScriptAssemblies" / ("NexusFramework." + module + ".dll")).is_file() != present:
            raise RuntimeError("Unexpected assembly " + module)
    cases = ElementTree.parse(result).findall(".//test-case")
    required = ["BaseAndPatchedBookRemainIndependent"] if profile in ("book", "inventory") else [
        "ReservedUseWaitsForSuccessAndDoesNotRepeatHealing", "CancelledOrInvalidOwnerPreservesReservedItem"]
    if profile == "all":
        required.extend(["LanguageChangesOnlyPresentation", "ReplacementAndPlaybackFailureLeaveOneReceipt",
                         "RecipeChangesOnlyNewSessions"])
    if (any(c.get("result") != "Passed" for c in cases) or
            any(not any(s in c.get("fullname", "") for c in cases) for s in required)):
        raise RuntimeError("Failed or incomplete potion tests")
    print(profile, "passed", len(cases), flush=True)


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("profile", choices=PROFILES)
    cli.add_argument("--unity", required=True, type=Path)
    cli.add_argument("--timeout", type=int, default=420)
    args = cli.parse_args()
    parent = ROOT / "TestResults/Potion"
    parent.mkdir(parents=True, exist_ok=True)
    host = Path(tempfile.mkdtemp(dir=parent, prefix=args.profile + "-"))
    print("Host", host, flush=True)
    packages = stage(host, args.profile)
    selected = "NexusFramework.Potion.Tests.BookTests"
    if args.profile in ("battle", "all"):
        selected = "NexusFramework.Inventory.Tests.InventoryDemoTests"
        if args.profile == "all":
            selected += ";NexusFramework.Potion.Tests.PotionTests"
    report = host / "results.xml"
    command = [str(args.unity.resolve()), "-batchmode", "-nographics", "-job-worker-count", "1",
               "-projectPath", str(host), "-runTests", "-testPlatform", "EditMode", "-testFilter", selected,
               "-testResults", str(report), "-logFile", str(host / "tests.log")]
    state = dict(command=command, requested=sorted(packages), exit=None)
    start = time.monotonic()
    try:
        state["exit"] = subprocess.run(command, timeout=args.timeout).returncode
    finally:
        state["seconds"] = time.monotonic() - start
        (host / "status.json").write_text(json.dumps(state, indent=2), encoding="utf-8")
    verify(host, args.profile, packages, report)
    if state["exit"] != 0:
        raise RuntimeError("Nonzero Unity exit")


if __name__ == "__main__":
    main()
