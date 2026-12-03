# T005 项目验证：Core、GAS 与交付链

## 内容清单

最后编辑版本：未发布

核对基准：工作区源码 `43649f9`，两包清单 `2.0.0`；以下运行记录不代表干净宿主发布验收。

| 内容 | 状态 | 依据 |
|---|---|---|
| EditMode 执行记录 | 已完成 | `43649f9`，2026-12-03，385/385；见历史执行记录。 |
| Luban 客户端表校验记录 | 已完成 | `43649f9`，2026-12-03，Agent 报告通过；不含导出、安装或行为验收。 |
| 干净宿主、Demo Play Mode、Player／IL2CPP 验收 | 未开始 | 未执行。 |
| Luban 生成到 ASC 端到端验收 | 未开始 | 未执行，需配套运行时样例。 |

## 范围

- NF.Core → 架构与消息 → ArchitectureFactory
- NF.Core → Carrier、Trait 与索引 → CarrierManager、DataTrait、CarrierIndex
- NF.Core → Identity 与 Tag → IdRegistry、KeyIndex、CarrierTagService
- NF.GAS → 架构与 ECS 调度 → GASArchitecture、WorldService
- NF.GAS → Carrier、Tag 与桥接 → GASEntityMapModel、EcsTagService
- NF.GAS → Ability 与 Timeline → AbilityService、ALTimelinePlayer
- NF.GAS → Effect、Attribute 与 MMC → EffectService、AttributeService
- NF.GAS → Cue 与事件 → CueService、SEventForwarder
- NF.GAS → 配置与代码生成 → ConfigModel、LubanConfigLoaderGenerator
- 项目工具链 → Luban → Luban.Agent、Luban CLI
- NF.Core → UPM 发布 → PackageValidator
- NF.GAS → UPM 发布 → PackageValidator

## 既有执行记录

以下为 2026-12-03 保存的运行证据；文档重构期间未重跑测试。

**2026-12-03，Windows / Unity `2022.3.62f2c1`。** 仓库 `manifest.json` 请求 Unity Test Framework `1.1.33`，而该检出的 `packages-lock.json` 解析为 `1.4.6`；测试输出本身不报告这个包的版本。该次运行基于 `43649f9`（源码和设置与两包 2.0.0 本地标签无差异，但未从标签安装）。项目自有 [Tests.asmdef](../../Assets/Tests/Tests.asmdef) 限 Editor 并要求 `UNITY_INCLUDE_TESTS`；见[依赖锁](../../Packages/packages-lock.json)了解仓库环境，例如仓库锁定 Burst `1.8.21`，而 GAS 发布包声明 `1.8.19`；两者不是同一安装验证。

| 检查 | 结果 | 执行证据 |
|---|---|---|
| `NexusFramework.Tests` / EditMode | **通过**：385/385，失败 0，跳过 0，不确定 0；201.1 秒。 | Unity Pipeline `test_status` 返回 `completed` 和 385 条用例结果；下节列可复现命令和代表用例。 |
| Luban 客户端表校验 | **通过**：退出码 0，无诊断错误。 | `Luban.Agent validate` 返回 `ok: true`、`result.validated: true`，命令见 [Luban 检查](#luban-checks)。 |
| 包文本校验、干净宿主安装、最低 Unity 版本、Demo Play Mode、Player / IL2CPP | **未执行** | 该次未运行发布校验器，也未创建全新宿主或 Player。 |
| Luban 全链重生成、逐字节对比、MCP、完整 ASC 表验收 | **未执行** | Agent 校验及 EditMode 内的桥接生成测试均已执行；不能替代端到端检查。 |

执行摘要来自工具终态，不是启动时的全零统计。Pipeline 的单项输出是本地会话证据（触发命令返回 `Temp/pipeline_test_status.json`），不会随 Git 发布；本页保存摘要和复现方式。

## 复现 EditMode

打开仓库工程，确认已解析依赖、脚本编译完成、没有正在进行的测试。在 Unity Test Runner 的 **EditMode** 运行 `NexusFramework.Tests`，或用仓库配置的 Unity Pipeline（若同时开了多个工程，用 `--project-path` 指定目标）：

```bash
unity command run_tests --mode editor --filter NexusFramework.Tests --filter_type assembly --async_tests true
```

```bash
unity command test_status
```

等到 `completed` 再读统计和失败详情。部分编辑器用例调用生成器、写回桥接文件或创建设置资产；宜在干净工作区运行，随后检查 Git 差异。

## Core Checks

| 验证目标 | 用例与预期 |
|---|---|
| 架构隔离、实例生命周期 | [ArchitectureFactoryTests](../../Assets/Tests/Core/ArchitectureFactoryTests.cs)：工厂 ID 分配、销毁和重建；旧句柄不应被当作新架构的持久引用。 |
| 索引与持久引用（[R011](../requirements/R011-identity-system.md)） | [CarrierIndexTests](../../Assets/Tests/Core/CarrierIndexTests.cs)、[CarrierTraitSerializationTests](../../Assets/Tests/Core/CarrierTraitSerializationTests.cs)、[KeyIndexTests](../../Assets/Tests/Core/KeyIndexTests.cs)：绑定后可查且清理受控，跨架构加载时，目标注册表预先登记的稳定键可还原为目标 ID，不依赖旧 ID。 |
| Tag 与事件 | [CoreTagTests](../../Assets/Tests/Core/CoreTagTests.cs)：父标签命中子标签、取消与销毁后清理、架构隔离。 |
| 性能基准 | 该次 56 项 Core 性能命名空间用例通过；未对测量数值做统计复核或定义通用容量承诺。测试入口见 [历史证据](#历史证据)。 |

## GAS Checks

- [Smoke](../../Assets/Tests/Smoke/GASSmokeTests.cs) 与[桥接](../../Assets/Tests/EntityGameObjectBindingTests.cs)检查 World/ASC 初始化、映射和解绑；[事件用例](../../Assets/Tests/Runtime/Events/EventBridgeTests.cs)检查内部队列、回调与分发，不覆盖 [Demo 的事件订阅](../issues/IS002-gas.md#事件订阅与转发不一致)。
- [Ability](../../Assets/Tests/ECS/AbilityPipelineTests.cs)、[Timeline](../../Assets/Tests/ECS/TimelinePipelineTests.cs)：授予后请求状态变化，推进测试组再断言，而不是把 `TryActivate` 返回值当成功。
- [Effect](../../Assets/Tests/ECS/EffectPipelineTests.cs)、[堆叠](../../Assets/Tests/ECS/EffectStackingTests.cs)、[效果 Tag](../../Assets/Tests/ECS/EffectTagTests.cs)、[属性](../../Assets/Tests/Services/AttributeServiceTests.cs)、[Cue](../../Assets/Tests/ECS/CuePipelineTests.cs)：核对生命周期、属性读值、堆叠限制、标签检查和表现实体状态。
- [ECS Tag](../../Assets/Tests/Services/EcsTagServiceTests.cs)检查配置 Code 往返；[资源分项用例](../../Assets/Tests/Stress/MemorySafetyTests.cs)分别检查移除能力和销毁含属性的 ASC，不覆盖有活动或待激活 Ability/Effect 的[整角色销毁](../issues/IS002-gas.md#销毁-asc-不级联)，也不测原生泄漏计数。EditMode 不覆盖实际画面、音效或设备表现。

## Luban Checks

- [R003 验收标准](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/requirements/R003-luban-config-loader-helper-methods.md#4-验收标准)：[XParamFillerTests](../../Assets/Tests/Config/XParamFillerTests.cs) 和[生成器测试](../../Assets/Tests/Editor/LubanConfigLoaderGeneratorTests.cs)覆盖参数映射、文件非空、加载器可实例化及部分缺少数据场景。本轮 `Generator_Execute_DoesNotThrow` 与 `Generator_OutputFile_ExistsAndNotEmpty` 均通过，不当作从表格重新导出或全部字段映射都正确。
- [R004 验收标准](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/requirements/R004-runtime-asc-creation-from-luban.md#4-验收标准)：[ConfigWorkflowTests](../../Assets/Tests/Config/ConfigWorkflowTests.cs)里的 `FullWorkflow_JsonToModelToService` 使用模拟 Tag JSON 和预先填充的效果；不能据此确认真实表到 ASC 的完整验收。端到端需按[生成指南](../guides/G004-luban-workflow.md)实际装载表格，再核对等级、属性、标签、初始能力及未知 ASC ID 的行为。
- [R005 验收标准](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/requirements/R005-luban-ai-toolchain.md#验收标准)：2026-12-03 只运行了客户端配置校验。逐字节回归、机器诊断格式、完整 schema、MCP 和历史技能要求没有在该次运行中验收。

```bash
dotnet Tools/Luban.Agent/Luban.Agent.dll validate --conf Assets/Demo/Table/luban.conf -t client
```

## Release Checks

1. 在仓库运行 `Tools > NexusFramework > Validate Packages` 并记录诊断。它是文本校验，不测试 Git 依赖安装。
2. 在干净宿主按[安装指南](../guides/G001-install-and-release.md#install)先测 Core 单装，再测 Core + GAS；记录实际编辑器版本、解析后的依赖版本和包标签。通过条件包括无 UPM 错误、无编译错误、最小示例实际走通。
3. 根据发布目标验证所需的 Player 构建与 Smoke，尤其验证 IL2CPP 下 Trait 类型恢复和实际 Demo Player 生命周期。发布兼容性只记录已经测到的组合。

## 历史证据

以下链接指向 `core-v2.0.0` 固定快照中保存的原记录。**快照标签是报告的查阅位置，不是测试执行版本。**

- [Carrier 基线](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-17-carrier-performance-baseline.md)、[Trait 与序列化](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-17-datatrait-performance-baseline.md)、[高频路径](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-17-carrier-trait-hotpath-baseline.md)、[工厂场景](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-17-factory-scenario-baseline.md)：2026-11-17 的 Editor/Mono 历史基准，原执行提交未由本轮确认。用例分别见 [CarrierPerformanceTests](../../Assets/Tests/Stress/CarrierPerformanceTests.cs)、[DataTraitPerformanceTests](../../Assets/Tests/Stress/DataTraitPerformanceTests.cs)、[CarrierTraitHotPathTests](../../Assets/Tests/Stress/CarrierTraitHotPathTests.cs)、[FactoryScenarioTests](../../Assets/Tests/Stress/FactoryScenarioTests.cs)。
- [A1 修复记录](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-17-a1-trait-deserialization-fix.md)与 [11-19 Identity 修复验证](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-19-identity-review-fixes.md)：前者记录历史故障和修复；后者第一轮记录 324 个 EditMode 通过，第二轮有另外的变更，不混用统计。当地 `TestResults/` 文件不随标签分发。
- [旧 GAS 测试计划](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/tests/T001-gas-test-suite.md)、[生成器草案](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/tests/T003-luban-config-loader-generator.md)、[JSON 测试数据进度](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/progress/T003-luban-json-test-data.md)和[工具链接入任务](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/tasks/T004-luban-ai-toolchain.md)：保留原计划和分项执行结论，不用旧的计划用例数替代当前运行结果。
