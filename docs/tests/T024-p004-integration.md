# T024 P004 合入与重复施法联验

2026-12-12，Windows Unity `2022.3.62f2c1`，协调工作区 `feat/ecs-carrier-foundation`。本地合并提交 `f70b89b0de73211a574d14a0be02dd7f4a5e6e34` 的受测树为 `81c3b2283419c47fcd617b6e0191aceb76d3c391`。以 `18cc588`（含 Core 引用隔离、普通 Cue）为起点，合入 `52a81f7`（即时冷却及级联）、`0ef1251`（Demo）、`dfaf1c2`（外部宿主测试）及 `721df08`（GAS 官方表格首切）。未合入 Inventory。

## 执行结果

通过 Unity 批处理启用图形设备，以 `-runTests -testPlatform EditMode` 无筛选执行。每次再用全名筛选 `NexusFramework.GasConfigOfficial.Tests.GasConfigOfficialTests.EditorToolsValidateAndGenerateEmptyProject`。核对两轮 NUnit XML，单跑用例均与全量唯一跳过项同名，未重复累计。

| 受测版本 | 全量通过 / 失败 / 跳过 | 生成专项 | 本地 XML（Logs/） |
|---|---|---|---|
| `f70b89b`，不含重施法补丁 | 673 / 0 / 1 | 1/1 | `p004-f70b89b-all.xml`、`p004-f70b89b-generate.xml` |
| `f70b89b` 加 [Demo 重施法补丁](../implementations/p004-demo-recast.md)及 4 个新用例 | 677 / 0 / 1 | 1/1 | `p004-recast-final-all.xml`、`p004-recast-final-generate.xml` |

## 复现及复验

- 原有场景用例通过 `EnterPlayMode` 加载真实 `EmberheartDemo`，模拟 Q、F1 入口：一次火球只激活一次，玩家 HP 500 → 450、MP 200 → 170，敌人 HP 500 不变；另验 29 MP 时不激活。不是物理键盘输入，也不是全量 PlayMode 套件。
- 合并后新增的四个 Demo 宿主用例在补丁前全部失败：技能 1001–1004 冷却后重试，激活次数预期 2、实际 1（`p004-recast-before.xml`）。修复后 Demo 专项 6/6（`p004-recast-after.xml`），四个技能均在冷却期间拒绝重施、标签过期后可再次激活，火球两次累计消耗 60 MP。最终全量包含这 6 项。
- 全量同时覆盖 [Core 引用隔离](core-r012-reference-isolation.md)、[普通 Cue](gas-cue-tag-conditions.md)、[同 tick 冷却](ecs-gas-same-tick-cooldown.md)、[外部宿主](config-external-host-probe.md) 和 [官方表格](gas-config-onboarding-official.md)。本体与覆盖的新角色发布 HP 分别为 125.5 和 240.5。显式试验调用 Editor 工具校验、生成和核对空表，没有手工点击菜单。

未运行 Player 构建、独立 UPM、跨机器分发或规模测试；不证明 P004 全部条目已解决。合并后补丁与本报告未包含在 `f70b89b`。
