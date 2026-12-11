"""用真实 Excel 和 Luban CLI 验证正式 Config 接入工具。"""

import json
from os import replace
from pathlib import Path
import runpy
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from xml.etree import ElementTree
from zipfile import ZipFile, ZIP_DEFLATED


CLI = Path(__file__).resolve().with_name("config_data_packs.py")
XML = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"


def run(*args):
    return subprocess.run([sys.executable, "-I", str(CLI), *map(str, args)], capture_output=True, text=True, encoding="utf-8")


def change_cells(workbook, values):
    # 只在夹具副本内修改需要验证的列；保留其余表格部件。
    sheet = "xl/worksheets/sheet1.xml"
    sibling = workbook.with_suffix(".patched.xlsx")
    with ZipFile(workbook) as source, ZipFile(sibling, "w", ZIP_DEFLATED) as copy:
        payload = source.read(sheet)
        if b"<!DOCTYPE" in payload.upper() or b"<!ENTITY" in payload.upper():
            raise ValueError("The test fixture must not contain XML entities or a doctype.")
        root = ElementTree.fromstring(payload)
        for cell in root.findall(f".//{{{XML}}}c"):
            if cell.get("r") not in values:
                continue
            for child in list(cell):
                cell.remove(child)
            cell.set("t", "inlineStr")
            inline = ElementTree.SubElement(cell, f"{{{XML}}}is")
            ElementTree.SubElement(inline, f"{{{XML}}}t").text = values[cell.get("r")]
        for name in source.namelist():
            copy.writestr(name, ElementTree.tostring(root, encoding="utf-8") if name == sheet else source.read(name))
    sibling.replace(workbook)


class ConfigToolTests(unittest.TestCase):
    def setUp(self):
        self.temp = TemporaryDirectory(prefix="nf-config-tools-tests-")
        self.addCleanup(self.temp.cleanup)
        self.project = Path(self.temp.name) / "business"
        self.output = Path(self.temp.name) / "output"
        self.config = self.project / "config-pack.json"
        self.require_success(run("init", self.project))

    def require_success(self, result):
        self.assertEqual(result.returncode, 0, result.stderr + result.stdout)
        return result.stdout

    def generate(self, *args):
        return run("generate", self.config, "--output-root", self.output, *args)

    def test_init_preserves_existing_inputs_and_generate_is_reproducible(self):
        data = self.config.read_bytes() + b"\n"
        self.config.write_bytes(data)
        self.assertIn("Created 0 ", self.require_success(run("init", self.project)))
        self.assertEqual(self.config.read_bytes(), data)
        self.require_success(self.generate())
        self.require_success(self.generate("--check"))
        self.assertIn("RegisterAll", (self.output / "Generated/ConfigPackRegistration.cs").read_text(encoding="utf-8"))

    def test_diff_reports_key_differences_and_rejects_column_type_changes(self):
        def diff():
            return run("diff", self.project / "luban.conf", self.project / "Overlay/luban.conf")

        table = "tbconfigdemoprobe"
        report = json.loads(self.require_success(diff()))
        self.assertTrue(report["compatibleOverlay"])
        self.assertEqual(report["tables"][table]["keys"], {"added": ["com.nexus.resources:item.elixir"], "removed": ["core:item.bandage"]})
        change_cells(self.project / "Overlay/items.xlsx", {"D2": "string", "D5": "24", "D6": "8"})
        rejection = diff()
        self.assertEqual(rejection.returncode, 2, rejection.stderr)
        report = json.loads(rejection.stdout)
        self.assertFalse(report["compatibleOverlay"])
        self.assertEqual(report["tables"][table]["columns"]["changed"], {"stack_limit": {"before": "int", "after": "string"}})
        build = self.generate()
        self.assertEqual(build.returncode, 2)
        self.assertIn("Incompatible overlay", build.stderr)
        self.assertFalse(self.output.exists())

    def test_publish_restores_previous_files_on_mid_batch_failure(self):
        module = runpy.run_path(str(CLI))
        publish = module["publish"]
        self.output.mkdir()
        code = self.output / "NewCode.cs"
        data = self.output / "Table.json"
        added = self.output / "Added.json"
        owner = self.output / ".nf-config-generated.json"
        for path, content in ((code, b"old code"), (data, b"old data"), (owner, b"old owner")):
            path.write_bytes(content)

        def fail_on_data(source, target):
            if target == data:
                raise PermissionError("Fixture: cannot replace data file.")
            replace(source, target)

        publish.__globals__["replace"] = fail_on_data
        with self.assertRaisesRegex(module["BuildError"], "without retaining partial outputs"):
            publish({code: "new code", added: "added", data: "new data", owner: "new owner"})
        self.assertEqual(code.read_bytes(), b"old code")
        self.assertEqual(data.read_bytes(), b"old data")
        self.assertEqual(owner.read_bytes(), b"old owner")
        self.assertFalse(added.exists())
        self.assertFalse(list(self.output.glob(".nf-config-*.tmp")))

    def test_build_does_not_overwrite_unowned_source_files(self):
        path = self.output / "Generated/DemoItemRow.cs"
        path.parent.mkdir(parents=True)
        path.write_text("// User-owned content\n", encoding="utf-8")
        result = self.generate()
        self.assertEqual(result.returncode, 2)
        self.assertIn("Refusing to overwrite", result.stderr)
        self.assertEqual(path.read_text(encoding="utf-8"), "// User-owned content\n")
        self.assertFalse((self.output / "Resources").exists())


if __name__ == "__main__":
    unittest.main()
