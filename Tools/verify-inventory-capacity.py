"""Measure the Windows Editor on an otherwise idle machine. This sets no product budget."""
import argparse
import json
import os
from pathlib import Path
import platform
import runpy
import subprocess
import tempfile
import time
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
ALL = runpy.run_path(str(ROOT / "Tools/verify-all-upm.py"))
READ = ALL["READ"]
SUITE = "NexusFramework.Inventory.Tests.InventoryServiceTests."


def save(path, value):
    path.write_text(json.dumps(value, indent=2), encoding="utf-8")


def run(host, args, size, method, batch):
    log, xml = host / (batch + ".log"), host / (batch + ".xml")
    state = host / (batch + ".json")
    if any(file.exists() for file in (log, xml, state)):
        raise FileExistsError(batch)
    other = subprocess.check_output(["tasklist.exe", "/FI", "IMAGENAME eq Unity.exe", "/FO", "CSV", "/NH"])
    if b'"unity.exe"' in other.lower():
        raise RuntimeError("Another Editor is running. Do not overlap measurements.")
    name = SUITE + method
    cmd = [str(args.unity.resolve()), "-batchmode", "-nographics", "-job-worker-count", "1",
           "-projectPath", str(host), "-runTests", "-testPlatform", "EditMode", "-testFilter", name,
           "-testResults", str(xml), "-logFile", str(log)]
    result = dict(command=cmd, exit=None, items=size, os=platform.platform(), cpu=platform.processor(),
                  processors=os.cpu_count(), timeout=False)
    start = time.monotonic()
    try:
        env = dict(os.environ, NF_INVENTORY_ITEMS=str(size))
        result["exit"] = subprocess.run(cmd, env=env, timeout=args.timeout).returncode
    except subprocess.TimeoutExpired:
        result["timeout"] = True
        raise
    finally:
        result["seconds"] = time.monotonic() - start
        save(state, result)
        print(batch, "exit", result["exit"], "seconds", round(result["seconds"], 1), flush=True)
    cases = ElementTree.parse(xml).findall(".//test-case")
    if (result["exit"] != 0 or len(cases) != 1 or cases[0].get("fullname") != name
            or cases[0].get("result") != "Passed"):
        raise RuntimeError("Explicit test failed, omitted or stopped by memory/time guard")
    traces = [line for line in log.read_text(encoding="utf-8", errors="replace").splitlines()
              if line.startswith("R013F ")]
    if len(traces) != (7 if method == "BattleComparison" else 3):
        raise RuntimeError("Incomplete sample")
    save(host / (batch + "-samples.json"), traces)
    for line in traces:
        print(line[:144], flush=True)


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--unity", type=Path, required=True)
    cli.add_argument("--timeout", type=int, default=480)
    cli.add_argument("--lock", type=Path)
    cli.add_argument("--items", type=int, default=10000)
    args = cli.parse_args()
    if not 1000 <= args.items <= 500000 or args.items % 1000:
        cli.error("Use a multiple of 1000 between 1000 and 500000.")
    parent = ROOT / "TestResults/Capacity"
    parent.mkdir(parents=True, exist_ok=True)
    host = Path(tempfile.mkdtemp(dir=parent, prefix="measure-"))
    print("Host", host, flush=True)
    requested = ALL["stage"](host, "inventory-gas")
    if args.lock:
        lock = READ(args.lock)["dependencies"]
        actual = {key for key in lock if key.startswith("com.nexusframework.") or key == ALL["MANIFEST"]["LUBAN"]}
        if actual != requested:
            raise ValueError("Use an Inventory + GAS lock from the same package set")
        for key in requested:
            if lock[key]["source"] != "local":
                raise ValueError("Expected local package")
            lock[key]["version"] = "file:../Local/" + key
        save(host / "Packages/packages-lock.json", {"dependencies": lock})
    save(host / "source.json", dict(requested=sorted(requested),
         commit=subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()))
    run(host, args, 10000, "BattleComparison", "smoke")
    run(host, args, args.items, "InventoryLoadBaseline", "inventory")
    run(host, args, args.items, "BattleComparison", "mixed")


if __name__ == "__main__":
    main()
