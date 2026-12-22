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
MATRIX = CLI.parents[2] / "Assets/Tests/ConfigDataPacks/Editor/Resources/P006RowKeyContract.json"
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
        presets = (self.output / "Generated/ConfigPresetRegistration.cs").read_text(encoding="utf-8")
        self.assertIn("class DemoItemRowPreset", presets)
        self.assertIn("@StackLimit = row.@StackLimit", presets)

    def test_legacy_project_keeps_its_output_set(self):
        config = json.loads(self.config.read_text(encoding="utf-8"))
        config.pop("generatePresets")
        self.config.write_text(json.dumps(config), encoding="utf-8")
        self.require_success(self.generate())
        self.require_success(self.generate("--check"))
        self.assertFalse((self.output / "Generated/ConfigPresetRegistration.cs").exists())

    def test_real_excel_rejects_bad_keys_without_replacing_existing_outputs(self):
        """用真实工作簿触发预检；失败时 C#、JSON 和所有权清单逐字节保持。"""
        self.require_success(self.generate())
        self.require_success(self.generate("--check"))
        previous = self.snapshot_outputs()
        self.assertIn("Generated/.nf-config-generated.json", previous)
        for relative, key in (
            ("Data/items.xlsx", "core:Item.tonic"),
            ("Overlay/items.xlsx", "com.unknown:item.tonic"),
            ("Overlay/items.xlsx", "core:item.absent"),
        ):
            workbook = self.project / relative
            original = workbook.read_bytes()
            try:
                change_cells(workbook, {"B5": key})
                for flags in (("--check",), ()):
                    with self.subTest(key=key, flags=flags):
                        result = self.generate(*flags)
                        pack = "core" if relative.startswith("Data/") else "com.nexus.resources"
                        self.assertEqual(result.returncode, 2, result.stderr + result.stdout)
                        self.assertIn(pack, result.stderr)
                        self.assertIn("tbconfigdemoprobe", result.stderr)
                        self.assertIn(key, result.stderr)
                        self.assertRegex(result.stderr, r"(?i)\brow\b[^\r\n\d]*\d+")
                        self.assertEqual(self.snapshot_outputs(), previous)
            finally:
                workbook.write_bytes(original)
                # 即使旧实现误发过坏产物，也把测试临时输出恢复到同一合法对照。
                for relative_output, content in previous.items():
                    (self.output / relative_output).write_bytes(content)

    def snapshot_outputs(self):
        """快照完整产物树，同时检测新建文件及已有文件内容变化。"""
        return {path.relative_to(self.output).as_posix(): path.read_bytes()
                for path in sorted(self.output.rglob("*")) if path.is_file()}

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


class RowKeyContractTests(unittest.TestCase):
    """预检直接消费中立矩阵生成的 JSON；真实 Excel 链路由独立用例覆盖。"""

    def test_shared_matrix_matches_export_preflight(self):
        """预检断言特定包、表、行、键及原因；成功时检查原始导出字节文本未重写。"""
        module = runpy.run_path(str(CLI))
        matrix = json.loads(MATRIX.read_text(encoding="utf-8"))
        self.assertEqual(matrix["version"], 1)
        self.assertTrue(matrix["cases"])
        for example in matrix["cases"]:
            with self.subTest(case=example["name"]), TemporaryDirectory(prefix="nf-config-keys-") as temp:
                self.check_example(module, example, Path(temp))

    def check_example(self, module, example, root):
        """将紧凑的中立行数据展开为 Luban JSON 列；不复刻预检算法。"""
        packs = example["packs"]
        validate = module["validate_packs"]
        error = module["BuildError"]
        kind = example.get("error")
        if kind == "InvalidPackId":
            with self.assertRaisesRegex(error, "Invalid or duplicate pack ID"):
                validate(packs)
            return
        validate(packs)
        schemas, folders, inputs = [], [], {}
        for index, pack in enumerate(packs):
            folder = root / f"source{index}"
            (folder / "data").mkdir(parents=True)
            folders.append(folder)
            schemas.append(({}, pack["tables"]))
            for name, rows in pack["tables"].items():
                text = json.dumps([{"ID": key, "value": value, "is_void": is_void}
                                   for key, value, is_void in rows], ensure_ascii=False, indent=2)
                (folder / "data" / f"{name}.json").write_text(text, encoding="utf-8")
                inputs[pack["id"], name] = text
        preflight = module["preflight_rows"]
        if kind is None:
            self.assertEqual(preflight(packs, schemas, folders), inputs)
            return
        with self.assertRaises(error) as failure:
            preflight(packs, schemas, folders)
        index = example.get("failurePack", len(packs) - 1)
        table, row = example["table"], example["row"]
        key = packs[index]["tables"][table][row][0]
        message = str(failure.exception)
        self.assertIn(f"Pack '{packs[index]['id']}'", message)
        self.assertIn(f"{table}.json", message)
        self.assertIn(f"row {row + 1} (ID={key!r})", message)
        self.assertIn({"InvalidRowKey": "Invalid row key",
                       "DuplicateRowKey": "Duplicate row key",
                       "UnknownNamespace": "Unknown row namespace",
                       "ForeignRowNotFound": "An existing foreign row is required"}[kind], message)


if __name__ == "__main__":
    unittest.main()
