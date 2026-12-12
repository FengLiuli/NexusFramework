# IS002：GAS 表格接入首例验收

基线：`a2cbd4e8462eeab07a9e2f0b5565dd8f1774b010`。实现与正式切片见 [实现记录](../implementations/gas-config-onboarding-probe.md)。

## 生成验证

从仓库根运行，正常生成和 `--check` 均通过，工具核对 11 个自管文件。`diff` 判定覆盖兼容，仅报告覆盖额外增加的坏引用 ASC 键；这是列和行键对比，不是业务引用校验。

```bash
python -I Tools/ConfigDataPacks/config_data_packs.py generate Tools/GasConfigOnboardingProbe/config-pack.json --output-root Assets/Tests/GasConfigOnboarding
```

```bash
python -I Tools/ConfigDataPacks/config_data_packs.py generate Tools/GasConfigOnboardingProbe/config-pack.json --output-root Assets/Tests/GasConfigOnboarding --check
```

```bash
python -I Tools/ConfigDataPacks/config_data_packs.py diff Tools/GasConfigOnboardingProbe/luban.conf Tools/GasConfigOnboardingProbe/Overlay/luban.conf
```

另在本工作树忽略目录复制输入工程，保留四个工作簿的 `##var`、`##type`、`##` 三行，删除其余行，指向独立输出执行 `generate` 和 `--check`，均通过，四个 JSON 均为 `[]`。这是空表生成能力验证，不是 Editor 创建入口验收。

## Unity EditMode：4/4 通过

Unity `2022.3.62f2c1`，独立工作树，`-batchmode -runTests -testPlatform EditMode -assemblyNames NexusFramework.GasConfigOnboarding.Tests`。最终 NUnit XML：`Logs/gas-config-onboarding-verified.xml`；日志：`Logs/gas-config-onboarding-verified.log`。建角用例验证 `EndFrame` 后已发布 Carrier 数不变，下一次 `TryBeginFrame` 后才增加一个。

| 输入 | 生产角色发布后的结果 |
|---|---|
| 只登记 `core` | 属性集和 ASC 表均为 `Created`；读到等级 **3**、HP **125**。 |
| 登记 `core` + `com.nexus.gasprobe` | 两张覆盖表均为 `Merged`；同一配置键的新角色读到等级 **7**、HP **240**。 |
| 读取覆盖工作簿的坏引用 ASC | 包和表注册成功，业务映射在创建 GAS 宿主前拒绝。异常指明 `tbgasonboardingascs[com.nexus.gasprobe:gas.asc.broken].attribute_set_id` 及 `tbgasonboardingattrsets[core:gas.attrset.missing]`。 |
| 同一 GAS 宿主在 `Initialize()` 后登记并映射 | 包合并成功，生产角色也成功发布；等级读到 **7**，HP 查不到，直接证实属性集安装时序阻断。 |

覆盖和本体各启动独立 GAS 宿主；不是对在世角色应用热重载。未运行 PlayMode、Player、全量 EditMode 回归或不依赖 Python 的 Editor 模板创建。没有改公共运行时、旧 GAS Loader、现有生产宿主测试或共享 IS004。
