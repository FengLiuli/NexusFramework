# T005 项目验证：Core、GAS 与交付链

## 内容清单

最后编辑版本：2.1.1

本页分别记录 `43649f9`（两包清单 `2.0.0`）的历史证据、[`2.1.0` 的 D015 验证记录](#d015-验证记录)与 [Core `2.1.1` 补丁复验](#core-211-verification)。工作区测试、本地 UPM 安装和从远端标签安装分别记录。

| 内容 | 状态 | 依据 |
|---|---|---|
| EditMode 执行记录 | 已完成 | `43649f9`，2026-12-03，385/385；见历史执行记录。 |
| Luban 客户端表校验记录 | 已完成 | `43649f9`，2026-12-03，Agent 报告通过；不含导出、安装或行为验收。 |
| [D015 工作区验证记录](#d015-验证记录) | 已完成 | 2026-12-04：已归档编译、EditMode、独立 Core 和 Demo 的实际结果；不表示 R012 全部验收。 |
| 干净宿主、Demo Play Mode、Player／IL2CPP 发布验收 | 未开始 | 尚未从发布标签执行；D015 工作区冒烟另列。 |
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

## D015 验证记录

2026-12-04，Windows / Unity `2022.3.62f2c1`；测试对象为 [I002](../implementations/I002-core-service-composition.md) 对应的未发布工作区。未重跑改动前基线；上文的 385/385 属于历史版本。

### 验证方式

- **编译与 EditMode**：在仓库工程执行 `unity command recompile`，用 `recompile_status` 确认终态，再按[复现 EditMode](#复现-editmode)运行全量测试。收尾专项使用 `unity command run_tests --mode editor --filter NexusFramework.Core.Tests --async_tests true`，同样用 `test_status` 读取最终统计。性能夹具在计时前准备创建描述，分别测热路径判活／按值读与冷路径副本；新旧用例的耗时不可直接对比。
- **独立 Core UPM**：在同版本 Unity 新建宿主，仅在 manifest 引用本地 Core 包，不装 GAS／Entities、不添加 `csc.rsp`。用 batchmode 的 `-executeMethod` 启动最小架构，经工厂执行默认装配，并断言 MMC `100 → 23`、非法修改不写入、Tag 层级与反查、销毁及 ID 隔离与复用。核对解析出的包、进程退出码和成功标志。仓库的 [Tests.asmdef](../../Assets/Tests/Tests.asmdef) 引用 GAS 和 Entities，在仓库筛选 Core 用例不能替代这项检查。
- **Demo Play Mode**：打开 [EmberheartDemo](../../Assets/Demo/Scenes/EmberheartDemo.unity)，确认玩家与敌人均已建好；用 `SimulateQ()` 发起技能 `1001`，以实际执行日志和 `SimulateF1()` 的读值分别记录执行与数值，退出 Play Mode 后检查关闭日志。技能请求成功不等于伤害与消耗符合预期。

### 执行结果

| 阶段 | 实际结果 |
|---|---|
| `2.1.0` 发布包文本校验 | 在 Unity `2022.3.62f2c1` 调用 `PackageValidator.ValidateAll()`，返回空错误列表。该项不验证从 Git 标签安装。 |
| 整合编译 | 首轮发现 Unity NUnit 不支持 `NonParallelizable`、索引扩展接收类型不匹配、Tag 索引夹具仍使用旧构造；修正后编译通过。 |
| 首轮 EditMode | **442/443 通过**，约 309 秒。`CarrierIndexDispatchTests.FaultyIndex_DoesNotBlockOthers_AndEventStillFires` 失败；随后将销毁通知与允许复用 ID 的条件分开。 |
| 修正后 EditMode | `NexusFramework.Tests` **460/460 通过**，失败、跳过、不确定均为 0，338.01 秒。 |
| 收尾专项复测 | 补上 Trait 挂载提交前的实例身份复核，并增加重复挂载、ID 服务拒绝直接清理、三项基线逐一缺失、销毁回调期间句柄不可复用的用例。编译通过，`NexusFramework.Core.Tests` **318/318 通过**，失败、跳过、不确定均为 0，328.69 秒。该次是 Core 专项，不是最后一批改动后的全量复测；两组统计不能相加。 |
| 独立 Core UPM | 首次因缺少 `JsonUtility` 编译失败；临时引用只用于隔离诊断。声明内置 JSON 模块依赖后，新宿主仅解析本地 Core 和 `com.unity.modules.jsonserialize@1.0.0`，没有使用 `csc.rsp`，退出码为 0，日志出现 `D015_CORE_ONLY_SMOKE_PASS`。 |
| Demo Play Mode | 玩家／敌人句柄为 `1`／`2`，观察到技能 `1001` 请求、火球逻辑执行及退出时的 `Shutting down`。授予四个技能时报告参数为空，`SimulateF1()` 读出的血量、法力与火球日志不一致，仅确认启动、进入技能执行路径和退出；详见 [IS002](../issues/IS002-gas.md#demo-技能参数与输出不一致)。 |

### 验收追踪

| R012 验收 | 用例与覆盖范围 |
|---|---|
| AC-R012-01/04/05：普通装配与两类依赖 | [ArchitectureFactoryTests](../../Assets/Tests/Core/ArchitectureFactoryTests.cs) 覆盖三项基线逐一缺省、精确契约、附加必需项按架构隔离、组件依赖、冻结、启动和失败回滚；独立宿主验证仅装 Core 也能经工厂启动。未完成逐项替换服务的完整启动与关闭矩阵。 |
| AC-R012-03：映射、发号与隔离 | [IDServiceTests](../../Assets/Tests/Core/IDServiceTests.cs) 覆盖混合分配、大 Code、冲突、两种回收入口、复用和保留域；独立宿主另检查架构间隔离。 |
| AC-R012-02/06/07：托管回归 | [索引](../../Assets/Tests/Core/CarrierIndexTests.cs)、[Tag](../../Assets/Tests/Core/CoreTagTests.cs)、[Trait 存读](../../Assets/Tests/Core/CarrierTraitSerializationTests.cs) 覆盖销毁可见性、句柄复用时序、反查清理、精确／父级 Tag 和稳定键恢复。 |
| AC-R012-08：读写可见性 | [MMC](../../Assets/Tests/Core/CarrierMmcTests.cs)、[可控帧夹具](../../Assets/Tests/Core/CarrierSnapshotTests.cs) 和 Base Trait 用例检查阶段顺序、失败不写入、同帧乱序、逐帧可见性及重复挂载。夹具实现 `ICarrierBatch`，复用共同执行器与真实 MMC：同帧汇总并合并同字段修改，发布前读旧值，发布后读新值并发成功事件。它不是完整 `ICarrierService`，不验证真实 Entities 调度、并发仲裁或跨实体原子性。 |
| AC-R012-09：GAS 装配 | [GAS 冒烟](../../Assets/Tests/Smoke/GASSmokeTests.cs) 覆盖配置创建、激活、清理、无效类型和通用销毁拒绝；Demo 未达到数值正确性验收。 |
| AC-R012-10：公开 API 迁移 | 对照 [I002 迁移表](../implementations/I002-core-service-composition.md#api-迁移与-core-示例)检查变更入口和仓库调用；未验证外部宿主的既有项目和存档。 |

未执行 Player／IL2CPP、最低支持版本、旧档兼容或 R013 生产快照验证。

<a id="core-211-verification"></a>

<a id="core-211-verification"></a>

## Core 2.1.1 补丁复验

环境：Windows、Unity `2022.3.62f2c1`。补丁工作树从 `core-v2.1.0`（`e67dd01`）分出，只交付 Core。

| 检查 | 实际结果 |
|---|---|
| 2.1.0 序列化基线 | `CarrierTraitSerializationTests` **9/9 通过**。只加新回归后，`FromJson` 和 `ApplyIdRefs` 两个变体均复现替代载体收到旧 Tag 的问题。 |
| 补丁 EditMode | 最终工作树的 `NexusFramework.Tests` **468/468 通过**，无失败或跳过，约 312 秒。两个新增变体均通过，确认替代载体未收到旧 Trait 或 Tag，旧号在读档结束后仍能复用。 |
| 包元数据 | 批处理执行 `PackageValidator.ValidateFromMenu`，输出“包校验通过”。 |
| 本地 UPM 单装 | 干净宿主解析 Core `2.1.1`，依赖锁仅包含 Core 和内置 JSON 模块。旧 API `IIdService`、`CarrierMmc.TryEvaluate()` 编译并执行成功，Carrier、Trait、Tag 保存与恢复冒烟通过。 |

不包含 GAS `2.1.0` 与 Core `2.1.1` 的安装组合、最低 Unity 版本、Player 或 IL2CPP 验收。

## ECS / GAS 主线集成复验

环境：Windows、Unity `2022.3.62f2c1`。将 `faf31de` 的句柄恢复保护移植到支持载体分域的开发分支后，Unity 编译通过，完整 EditMode 结果为 **563/563 通过**（无失败或跳过），包括 `FromJson` 和 `ApplyIdRefs` 销毁恢复目标的两个回归用例。包校验器 `PackageValidator.ValidateAll()` 返回空错误列表。

本轮没有重新验证独立三包 Git UPM 安装、Player/IL2CPP，或替代 ID 服务在回收阶段的自定义回调行为；不将此次工作区验收计为正式版本发布。

## 2.1.2 发布包安装复验

Windows、Unity `2022.3.62f2c1`。在干净宿主按三个候选标签从本地 Git 安装；包锁确认 Core、ECS、GAS 均来自 Git 且指向同一提交。补齐 ECS 的粒子系统模块与 GAS 的动画模块后，三包依赖解析和批处理编译通过，`PackageValidator.ValidateAll()` 无错误。运行时结果沿用集成版的 563 项 EditMode；未在独立宿主重新运行 Play Mode 示例或 Player/IL2CPP。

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
