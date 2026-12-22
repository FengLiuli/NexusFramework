"""Verify a local commit as Git UPM packages, or run its complete package validator."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
from xml.etree import ElementTree
import zipfile

ROOT = Path(__file__).resolve().parents[1]
CORE = "com.nexusframework.core"
CONFIG = "com.nexusframework.config"
LUBAN = "com.code-philosophy.luban"
ADDRESSABLES = "com.unity.addressables"


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def save(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, indent=2), encoding="utf-8")


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT, text=True, encoding="utf-8").strip()


def extract(host, commit, paths):
    archive = host / "candidate.zip"
    git("archive", "--format=zip", "--output=" + str(archive), commit, "--", *paths)
    with zipfile.ZipFile(archive) as stream:
        if stream.comment.decode() != commit:
            raise ValueError("Unexpected Git archive revision")
        for name in stream.namelist():
            if host not in (host / name).resolve().parents:
                raise ValueError("Outside isolated project")
        stream.extractall(host)


def stage(host, commit, mode):
    paths = ["ProjectSettings/ProjectVersion.txt", "Packages/packages-lock.json"]
    base = "Assets/NexusFramework"
    roots = [base + suffix for suffix in ("", ".Config", ".ECS", ".GAS", ".Inventory", ".Content", ".All")]
    if mode == "worktree":
        roots = sorted(p.relative_to(ROOT).as_posix() for p in (ROOT / "Assets").glob("NexusFramework*")
                       if (p / "package.json").is_file())
        for name in roots + ["Assets/Editor/NexusFrameworkValidation", "Assets/Tests/PackageValidation"]:
            shutil.copytree(ROOT / name, host / name)
    elif mode == "validate":
        paths += roots + ["Assets/Editor/NexusFrameworkValidation", "Assets/Tests/PackageValidation"]
    else:
        paths += ["Assets/Tests/ConfigDataPacks", "Assets/Tests/ConfigAddressables",
                  "Assets/ConfigDemo/ConfigDemoRunner.cs", "Assets/ConfigDemo/Generated"]
        for pack in ("core", "com.nexus.resources"):
            paths.append("Assets/ConfigDemo/Resources/DataPacks/" + pack + "/tbconfigdemoprobe.json")
    extract(host, commit, paths)
    # The archived lock identifies the Luban input. A fresh resolve must create the actual lock.
    original = host / "Packages/packages-lock.json"
    original.rename(host / "commit-lock.json")
    revision = read(host / "commit-lock.json")["dependencies"][LUBAN]["hash"]
    luban = ROOT / "Library/PackageCache" / (LUBAN + "@" + revision[:10])
    if read(luban / "package.json")["version"] != "1.2.0":
        raise ValueError("Unexpected Luban cache")
    target = host / "Local" / LUBAN
    shutil.copytree(luban, target, ignore=shutil.ignore_patterns(".git"))
    deps = {"com.unity.test-framework": "1.1.33", LUBAN: "file:../Local/" + LUBAN}
    if mode in ("validate", "worktree"):
        for package in roots:
            for key, value in read(host / package / "package.json")["dependencies"].items():
                if key.startswith("com.unity."):
                    deps[key] = value
        deps["com.unity.modules.audio"] = "1.0.0"
        # Validate against the full project's resolved Unity versions. A package minimum
        # (notably Burst) may be lower than the version that actually built this commit.
        locked = read(host / "commit-lock.json")["dependencies"]
        for key in list(deps):
            if key.startswith("com.unity.") and key in locked:
                deps[key] = locked[key]["version"]
        folder = host / "Assets/Tests/PackageValidation"
        (folder / "AllPackagesTests.cs").write_text("""
using System.IO;
using NUnit.Framework;
using NexusFrameworkValidation;
using UnityEngine;

public sealed class AllPackagesTests
{
    [Test]
    public void ScanAllPackages()
    {
        var errors = PackageValidator.ValidateAll();
        File.WriteAllLines(Path.Combine(Application.dataPath, "../validation.txt"), errors);
        Assert.AreEqual(0, errors.Count, string.Join("\\n", errors));
    }
}
""", encoding="utf-8")
    else:
        # The real catalog fixture copies the generated inputs by their original project path.
        # Compile only the Config consumer, without the separate Content demo and adapters.
        save(host / "Assets/ConfigDemo/NexusFramework.Config.Demo.asmdef",
             {"name": "NexusFramework.Config.Demo",
              "references": ["NexusFramework", "NexusFramework.Config", "Luban.Runtime"]})
        repository = Path(git("rev-parse", "--absolute-git-dir")).as_uri()
        for package, path in [(CORE, base), (CONFIG, base + ".Config")]:
            deps[package] = f"git+{repository}?path=/{path}#{commit}"
        if mode == "addressables":
            deps[ADDRESSABLES] = "1.22.3"
    save(host / "Packages/manifest.json", {"dependencies": deps})
    if mode == "worktree":
        save(host / "worktree.json", {f.relative_to(host).as_posix(): hashlib.sha256(f.read_bytes()).hexdigest()
                                      for f in sorted((host / "Assets").rglob("*")) if f.is_file()})
    save(host / "inputs.json", {"commit": commit, "mode": mode, "luban": revision,
        "tree": None if mode == "worktree" else git("rev-parse", commit + ":" + base + ".Config"),
        "archive": hashlib.sha256((host / "candidate.zip").read_bytes()).hexdigest()})


def check(host, report, commit, mode):
    lock = read(host / "Packages/packages-lock.json")["dependencies"]
    validate = mode in ("validate", "worktree")
    if not validate:
        for package in (CORE, CONFIG):
            found = lock[package]
            if found["source"] != "git" or found["hash"] != commit:
                raise ValueError("Unexpected resolution for " + package)
            cached = list((host / "Library/PackageCache").glob(package + "@*/package.json"))
            if len(cached) != 1 or read(cached[0])["version"] != ("2.2.0" if package == CORE else "0.1.0-pre.1"):
                raise ValueError("Unexpected candidate version")
        adapter = host / "Library/ScriptAssemblies/NexusFramework.Config.Addressables.dll"
        installed = mode == "addressables"
        if (ADDRESSABLES in lock) != installed or adapter.exists() != installed:
            raise ValueError("Unexpected optional dependency or assembly")
        if installed and lock[ADDRESSABLES]["version"] != "1.22.3":
            raise ValueError("Unexpected Addressables revision")
    suite = ElementTree.parse(report).getroot()
    cases = suite.findall(".//test-case")
    print("Passed", suite.get("passed"), "of", len(cases), flush=True)
    if not validate and (host / "Library/ScriptAssemblies/NexusFramework.Config.Addressables.Tests.dll").is_file() != installed:
        raise RuntimeError("Unexpected optional test assembly state")
    if len(cases) < (3 if validate else 96) or any(c.get("result") != "Passed" for c in cases):
        raise ValueError("Failed or incomplete test suite")
    if validate and (host / "validation.txt").read_text(encoding="utf-8-sig").strip():
        raise ValueError("Validation findings")


def run_suite(host, args, play=False):
    report = host / ("catalog.xml" if play else "results.xml")
    command = [str(args.unity.resolve()), "-batchmode", "-nographics", "-job-worker-count", "2",
               "-projectPath", str(host), "-runTests", "-testPlatform", "PlayMode" if play else "EditMode",
               "-testResults", str(report), "-logFile", str(host / ("catalog.log" if play else "tests.log"))]
    if play:
        command += ["-testFilter", "NexusFramework.Config.Tests.AddressablesDataPackSourceTests"]
    state = {"command": command, "exit": None, "timeout": False}
    start = time.monotonic()
    try:
        state["exit"] = subprocess.run(command, timeout=args.timeout, check=False).returncode
    except subprocess.TimeoutExpired:
        state["timeout"] = True
        raise
    finally:
        state["seconds"] = round(time.monotonic() - start, 2)
        save(host / ("catalog.json" if play else "status.json"), state)
    print("Unity exit", state["exit"], flush=True)
    if state["exit"] != 0:
        raise RuntimeError("Nonzero Unity exit")
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=["base", "addressables", "validate", "worktree"])
    parser.add_argument("--commit", required=True)
    parser.add_argument("--unity", type=Path, required=True)
    parser.add_argument("--timeout", type=int, default=360)
    args = parser.parse_args()
    commit = git("rev-parse", "--verify", "--end-of-options", args.commit + "^{commit}")
    parent = ROOT / "TestResults/ConfigCandidate"
    parent.mkdir(parents=True, exist_ok=True)
    host = Path(tempfile.mkdtemp(prefix=args.mode + "-", dir=parent))
    print("Host", host, flush=True)
    stage(host, commit, args.mode)
    check(host, run_suite(host, args), commit, args.mode)
    if args.mode == "addressables":
        cases = ElementTree.parse(run_suite(host, args, True)).findall(".//test-case")
        if len({c.get("fullname") for c in cases}) != 6 or any(
                ".AddressablesDataPackSourceTests." not in c.get("fullname", "")
                or c.get("result") != "Passed" for c in cases):
            raise RuntimeError("Incomplete or failed real catalog tests")


if __name__ == "__main__":
    main()
