"""Test the real editor menu and IMGUI button in a previously staged, inactive Emberheart host."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import time
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def observe(host, observation):
    editor = host / "Local/com.nexusframework.gas/Editor"
    source = ROOT / "Assets/NexusFramework.GAS/Editor"
    for name, replacements in {
        "GASSettingAsset.cs": [
            ("AssetDatabase.Refresh();", 'AssetDatabase.Refresh(); UnityEngine.Debug.Log("NF_EXPORT_REFRESH");')],
        "GASSettingsWindow.cs": [
            ("private GASSettingAsset _setting;",
             "private GASSettingAsset _setting; public Rect ProbeBounds { get; private set; } public Vector2? ObservedMouse;"),
            ('if (GUILayout.Button("导出 Luban JSON 表"',
             'if (Event.current.isMouse) { ObservedMouse = Event.current.mousePosition; Debug.Log($"NF_BUTTON {Event.current.type} local={ObservedMouse} bounds={ProbeBounds} enabled={GUI.enabled} hot={GUIUtility.hotControl}"); }\n'
             '            if (GUILayout.Button("导出 Luban JSON 表"'),
            ("_setting.RunFromEditor();\n            }",
             "_setting.RunFromEditor();\n            }\n            if (Event.current.type == EventType.Repaint) ProbeBounds = GUILayoutUtility.GetLastRect();")]
    }.items():
        original = (source / name).read_text(encoding="utf-8-sig")
        modified = original
        for before, after in replacements:
            if modified.count(before) != 1:
                raise ValueError("Unexpected source for " + name)
            modified = modified.replace(before, after)
        target = editor / name
        previous = host / "graphics.json"
        known = previous.exists() and read(previous).get(name) == hashlib.sha256(target.read_bytes()).hexdigest()
        if not known and target.read_text(encoding="utf-8-sig") not in (original, modified):
            raise ValueError("Unexpected staged assembly")
        if target.read_text(encoding="utf-8-sig") != modified:
            target.write_text(modified, encoding="utf-8")
        observation[name] = hashlib.sha256(target.read_bytes()).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("host", type=Path)
    parser.add_argument("--unity", type=Path, required=True)
    parser.add_argument("--batch", default="entries")
    parser.add_argument("--timeout", type=int, default=300)
    args = parser.parse_args()
    host = args.host.resolve()
    if (host.parent != (ROOT / "TestResults/Emberheart").resolve() or not host.name.startswith("tables-")
            or not args.batch.isalnum() or (host / "Temp/UnityLockfile").exists()):
        raise ValueError("Expected an inactive isolated Emberheart host")
    state = read(host / "status.json")
    cmd = list(state["command"])
    if (Path(cmd[cmd.index("-projectPath") + 1]).resolve() != host or
            Path(cmd[0]).resolve() != args.unity.resolve() or state["exit"] != 0):
        raise ValueError("Verify the original host before testing the export commands")
    for flag, ext in (("-testResults", ".xml"), ("-logFile", ".log")):
        file = host / (args.batch + ext)
        if file.exists():
            raise FileExistsError(file)
        cmd[cmd.index(flag) + 1] = str(file)
    cmd[cmd.index("-testFilter") + 1] = "ExportEntryTests"
    # IMGUI needs a graphics device even when the Editor remains in batch mode.
    if "-nographics" in cmd:
        cmd.remove("-nographics")
    probe = host / "Probe"
    if not probe.exists():
        probe.mkdir()
        for label in ["Good Path", "Bad Path"]:
            path = probe / "Work" / label
            shutil.copytree(host / "Assets/Demo/Table", path)
            if label == "Bad Path":
                (path / "luban.conf").write_text("{invalid", encoding="utf-8")
        (probe / "isolated.marker").write_text("isolated", encoding="utf-8")
    metadata = {"command": cmd, "exit": None}
    observe(host, metadata)
    fixture = ROOT / "Tools/Emberheart/ExportEntryTests.cs"
    shutil.copyfile(fixture, host / "Assets/Tests" / fixture.name)
    metadata["fixture"] = hashlib.sha256(fixture.read_bytes()).hexdigest()
    start = time.monotonic()
    try:
        metadata["exit"] = subprocess.run(cmd, timeout=args.timeout).returncode
    finally:
        metadata["seconds"] = time.monotonic() - start
        (host / (args.batch + ".json")).write_text(json.dumps(metadata, indent=2), encoding="utf-8")
    suite = ElementTree.parse(host / (args.batch + ".xml")).findall(".//test-case")
    for test in suite:
        print(test.get("name"), test.get("result"), (test.findtext("failure/message") or "")[:140])
    if len(suite) != 4 or any(t.get("result") != "Passed" for t in suite) or metadata["exit"] != 0:
        raise RuntimeError("Export entry tests failed or incomplete")


if __name__ == "__main__":
    main()
