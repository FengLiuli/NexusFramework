"""为 M2/M3 回归复用正式生成器，保留原有只注册本体的引导。"""

import argparse
from pathlib import Path
import runpy


FIXTURE = Path(__file__).resolve().parent
ROOT = FIXTURE.parents[1]
TOOL = runpy.run_path(str(FIXTURE.parent / "ConfigDataPacks/config_data_packs.py"))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Generate the Config Resources regression fixture.")
    parser.add_argument("--check", action="store_true")
    try:
        TOOL["sync"]({"codeDir": "Generated", "dataDir": "Resources/DataPacks", "packs": [
            {"id": "core", "priority": 0, "conf": "luban.conf"},
            {"id": "com.nexus.resources", "priority": 10, "conf": "Overlay/luban.conf"},
        ]}, FIXTURE, ROOT / "Assets/Tests/ConfigDataPacks/Editor", check=parser.parse_args().check, fixture=True)
    except TOOL["BuildError"] as error:
        parser.exit(2, f"{error}\n")
