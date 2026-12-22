"""Exercise the Unity subprocess lifecycle with disposable Python children."""
import json
from pathlib import Path
import runpy
import subprocess
import sys
import tempfile
import unittest


TOOLS = Path(__file__).resolve().parent
RUN = runpy.run_path(str(TOOLS / "unity_test_process.py"))["run_unity"]
CHILD = """
from pathlib import Path
import sys, time
if sys.argv[1] != '-':
    Path(sys.argv[1]).write_text(
        '<test-run result="Passed"><test-case result="Passed" '
        'fullname="StandaloneGasTests.CompilesWithoutConfig"/></test-run>', encoding='utf-8')
time.sleep(float(sys.argv[2]))
sys.exit(int(sys.argv[3]))
"""


def command(xml, delay, code=0):
    return [sys.executable, "-I", "-c", CHILD, str(xml), str(delay), str(code)]


class UnityTestProcessTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.xml = self.root / "results.xml"

    def test_waits_for_exit_after_xml_and_preserves_metadata(self):
        state = {"requested": ["a"]}
        result = RUN(command(self.xml, 0.7), self.xml, state)
        result.check_returncode()
        self.assertEqual(state["requested"], ["a"])
        self.assertEqual(state["timeoutSeconds"], 900)
        self.assertFalse(state["timeout"])
        self.assertIsNone(state["timeoutPhase"])
        self.assertEqual(state["exit"], 0)
        self.assertGreater(state["afterXmlSeconds"], 0.1)
        self.assertAlmostEqual(state["xmlObservedSeconds"] + state["afterXmlSeconds"],
                               state["seconds"], delta=0.002)

    def test_nonzero_exit_despite_xml(self):
        state = {}
        result = RUN(command(self.xml, 0, 2), self.xml, state)
        self.assertIsNotNone(state["xmlObservedSeconds"])
        self.assertEqual(state["exit"], 2)
        self.assertFalse(state["timeout"])
        with self.assertRaises(subprocess.CalledProcessError):
            result.check_returncode()

    def test_timeout_before_xml(self):
        state = {}
        with self.assertRaises(subprocess.TimeoutExpired) as err:
            RUN(command("-", 10), self.xml, state, timeout=0.3)
        self.assertEqual(err.exception.timeout, 0.3)
        self.assertTrue(state["timeout"])
        self.assertEqual(state["timeoutPhase"], "before_xml")
        self.assertIsNone(state["xmlObservedSeconds"])
        self.assertIsNone(state["afterXmlSeconds"])
        self.assertIsNone(state["exit"])

    def test_config_preserves_timeout_code_and_rejects_passing_xml(self):
        config = runpy.run_path(str(TOOLS / "verify-config-upm.py"))
        host = self.root / "GasOnly"
        (host / "Packages").mkdir(parents=True)
        (host / "Packages/packages-lock.json").write_text('{"dependencies":{}}', encoding="utf-8")

        def simulate(cmd, xml, state, timeout):
            self.assertEqual(timeout, 1.5)
            return RUN(command(xml, 10), xml, state, timeout)

        config["TEST_PROCESS"]["run_unity"] = simulate
        with self.assertRaisesRegex(ValueError, "Unity exit timeout"):
            config["run"](Path("unused"), host, "GasOnly", {}, timeout=1.5)
        state = json.loads((self.root / "GasOnly.json").read_text(encoding="utf-8"))
        self.assertEqual(state["code"], "timeout")
        self.assertEqual(state["timeoutPhase"], "after_xml")
        self.assertTrue(state["timeout"])
        self.assertIsNone(state["exit"])
        self.assertGreater(state["afterXmlSeconds"], 0)
        self.assertLess(state["seconds"], 5)

    def test_isolated_mode_and_existing_imports(self):
        for name in ("verify-all-upm.py", "verify-config-upm.py", "verify-gas-contracts.py"):
            with self.subTest(name=name):
                result = subprocess.run([sys.executable, "-I", TOOLS / name, "--help"],
                                        check=True, capture_output=True, text=True)
                self.assertIn("--timeout", result.stdout)
                self.assertIn("900", result.stdout)
        for name, dependency in (("verify-emberheart.py", "GAS"),
                                 ("verify-inventory-capacity.py", "ALL"),
                                 ("verify-potion.py", "ALL")):
            with self.subTest(name=name):
                module = runpy.run_path(str(TOOLS / name))
                self.assertTrue(callable(module[dependency]["stage"]))


if __name__ == "__main__":
    unittest.main()
