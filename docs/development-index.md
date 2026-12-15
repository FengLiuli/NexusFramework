# 开发索引

**外部 Unity 项目优先使用 [GitHub URL 安装](guides/G001-install-and-release.md#install)**。本地路径仅供源码联调；Inventory 和 All 不在本次远程安装范围。

最后编辑版本：未发布

未发布工作区的服务分层、域授权和 Carrier 分域见 [D015](designs/D015-core-service-composition.md)、[I003](implementations/I003-core-service-composition-fix.md)及 [T006](tests/T006-core-service-composition-fix.md#m4-verification)。Core / GAS `2.1.0` 的历史实现仍见 [I002](implementations/I002-core-service-composition.md)。里程碑与接续范围见 [P002 修复计划](plans/P002-core-service-composition-fix.md)。交付、验证、已知问题和规划按正文区分。

手册改写的范围与接入入口见 [I005](implementations/I005-developer-guides.md)，示例主流程实际执行记录见 [T008](tests/T008-developer-guides.md)。跨模块未交付、待验证与待裁决项见 [IS004 剩余工作](issues/IS004-development-backlog.md)；已知缺陷以各模块的原问题条目为准。

快速定位：[Core](#nfcore) · [ECS](#nfecs) · [GAS](#nfgas) · [工具链](#项目工具链) · [Config](#nfconfig) · [GAS.Config](#nfgasconfig) · [本地化](#本地化与宽表) · [ContentPacks](#nfcontentpacks) · [Inventory](#nfinventory独立工作树)

从[想法列表](brainstorm-index.md)追溯设计取舍。接续范围见 [P003](plans/P003-is004-next-delivery.md)，未结项与验收边界见 [P004](plans/P004-known-issues-closure.md)，集中验收结果见 [T025](tests/T025-p004-binding-cue-bridge.md)。

## 本地 UPM 安装（未发布）

[按 D013 生成安装清单](designs/D013-package-release.md#工作区本地安装)。六个功能包是 Core、ECS、GAS、Config、Content、Inventory；All 仅声明六包依赖，不含程序集。以下命令在仓库根目录任选其一，仅将输出的 `dependencies` 条目合并到外部工程的 `Packages/manifest.json`，不要覆盖原清单或在本仓库重复安装。

只装 GAS（自动带入 ECS、Core），或安装除库存外的五包：

```bash
python -I Tools/generate-upm-manifest.py gas
python -I Tools/generate-upm-manifest.py gas config content
```

Inventory 仍在独立工作树，未合入。完整安装需使用含 `CarrierGroupIndex.CopyTo` 的工作区 Core，并将示例路径换成含 `package.json` 的库存包目录：

```bash
python -I Tools/generate-upm-manifest.py all --inventory "D:/Deps/NexusFramework.Inventory"
```

下文按功能和程序集索引，不是一节一个包。联装 Config 后，GAS 的 `NexusFramework.GAS.Config` 和 Content 的 `NexusFramework.LocalizationForConfig` 才随各自功能包启用；`NexusFramework.Config.Addressables` 随 Config 交付，需另有 Unity Addressables。三者都无需单装 NF 适配包。Content 还包含本地化、内容包编排及其 SDK。安装验证见 [G008](guides/G008-config-data-packs.md#本地-upm-安装未发布)，源码迁移回归见 [T025](tests/T025-p004-binding-cue-bridge.md#2026-12-13-六包收拢后主树专项)。

## NF.Core

延迟关闭与外部宿主：[D017 设计与兼容](designs/D017-architecture-deferred-shutdown.md) · [T019 Core](tests/T019-core-deferred-shutdown.md) · [T021 ECS](tests/T021-ecs-deferred-shutdown.md) · [T022 Config](tests/T022-config-deferred-shutdown.md) · [引用隔离验收](tests/core-r012-reference-isolation.md)

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| 架构与消息 | `Architecture`、`ArchitectureFactory` | [D015 装配与生命周期](designs/D015-core-service-composition.md#装配与生命周期) · [装配源码](implementations/I003-core-service-composition-fix.md#架构与装配) · [工厂源码](implementations/I001-current-source-entrypoints.md#core-architecture) · [R012](requirements/R012-core-service-composition.md) · [关闭事件问题](issues/IS001-core.md#关闭后的事件监听) · [D016 派发与关闭（拟）](designs/D016-ecs-carrier-snapshot.md#关闭与故障) |
| Carrier、Trait 与索引 | `BaseCarrierService`、`BaseCarrierModel`、`CarrierIndex`、`CarrierGroupIndex` | [D015 实例分域](designs/D015-core-service-composition.md#carrier-实例按类型分域) · [读写契约](designs/D015-core-service-composition.md#carrier-两种读写模式) · [Carrier 源码](implementations/I003-core-service-composition-fix.md#carriertrait-与批次) · [索引源码](implementations/I001-current-source-entrypoints.md#core-carrier) · [R013 ECS Carrier 扩展](requirements/R013-ecs-carrier-extension.md) · [销毁分配问题](issues/IS001-core.md#载体销毁的索引快照分配) |
| Identity 与 Tag | `IDService`、`IDModel`、`BaseTagService`、`BaseTagModel` | [D015 ID 域与回收](designs/D015-core-service-composition.md#id-域与回收) · [ID 源码](implementations/I003-core-service-composition-fix.md#id) · [Tag 源码](implementations/I003-core-service-composition-fix.md#tag-与-mmc) · [R011 标识边界](requirements/R011-identity-system.md) · [来源判重问题](issues/IS001-core.md#重复注册的来源判定) |
| UPM 发布 | `PackageValidator`、`TransitionalApiScanner` | [发布设计](designs/D013-package-release.md) · [源码](implementations/I001-current-source-entrypoints.md#release) · [发布检查](tests/T005-project-verification.md#release-checks) |

## NF.ECS

[IS005 已知问题与架构风险](issues/IS005-ecs.md)：[World 扩展](issues/IS005-ecs.md#e05) · [Carrier 与战斗投影](issues/IS005-ecs.md#e04) · [同步写入能力](issues/IS005-ecs.md#e07) · [快照与容量验证](issues/IS005-ecs.md#e08)

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| World 与 ECS 执行 | `ECSRuntimeService` | [R013 库职责](requirements/R013-ecs-carrier-extension.md#库职责与依赖方向) · [D016 包边界与装配](designs/D016-ecs-carrier-snapshot.md#包边界与装配) · [切片 A 源码](implementations/I004-ecs-carrier-foundation.md#worldcarrier-与-trait) · [切片 A 验收](tests/T007-ecs-carrier-foundation.md#执行结果) |
| ECS Carrier、Trait 与索引 | `ECSCarrierService` | [R013 独立后端](requirements/R013-ecs-carrier-extension.md#独立后端与通用数据能力) · [D016 实例、Trait 与 Tag](designs/D016-ecs-carrier-snapshot.md#实例trait-与-tag) · [切片 A 源码](implementations/I004-ecs-carrier-foundation.md#worldcarrier-与-trait) · [切片 A 验收](tests/T007-ecs-carrier-foundation.md#执行结果) |
| 通用属性、规则与 Tag | `ECSCarrierService`、`ECSTagService` | [R013 通用数据能力](requirements/R013-ecs-carrier-extension.md#独立后端与通用数据能力) · [D016 实例、Trait 与 Tag](designs/D016-ecs-carrier-snapshot.md#实例trait-与-tag) · [A–B 存储与规则](implementations/I004-ecs-carrier-foundation.md#属性规则与来源-tag) · [切片 B 验收](tests/T007-ecs-carrier-foundation.md#切片-b-验收) |
| 批次与快照 | `ECSRuntimeService`、`CarrierSnapshot` | [R013 读写可见性](requirements/R013-ecs-carrier-extension.md#读写可见性) · [D016 批次执行](designs/D016-ecs-carrier-snapshot.md#批次执行与回执) · [切片 C 实现](implementations/I004-ecs-carrier-foundation.md#生产批次与快照) · [切片 C 验收](tests/T007-ecs-carrier-foundation.md#切片-c-验收) |

## NF.GAS

[IS005 战斗执行路径](issues/IS005-ecs.md)：[效果配置](issues/IS005-ecs.md#e01) · [初始标签](issues/IS005-ecs.md#e02) · [固定步长调度](issues/IS005-ecs.md#e03) · [World 访问](issues/IS005-ecs.md#e06) · [属性查找](issues/IS005-ecs.md#e09) · [角色回收](issues/IS005-ecs.md#e10)

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| 架构与 ECS 调度 | `GASArchitecture`、`BattleRuntime` | [G003 接入](guides/G003-gas-quickstart.md) · [R013 战斗归属](requirements/R013-ecs-carrier-extension.md) · [旧版装配](implementations/I003-core-service-composition-fix.md#gas-装配与-tag) |
| Carrier、Tag 与桥接 | `ECSCarrierService`、`ECSTagService`、`BattleTags` | [R004 创建 ASC](requirements/R004-runtime-asc-creation-from-luban.md) · [T023 条件与配置](tests/T023-is004-gas-config-integration.md) · [T024 级联与冷却](tests/T024-p004-integration.md) |
| Ability 与 Timeline | `STryActivateAbility`、`ALTimeline` | [D011 运行管线](designs/D011-gas-runtime.md#运行管线) · [T025 授予与激活](tests/T025-p004-binding-cue-bridge.md) |
| Effect、Attribute 与 MMC | `BattleAttributes`、`GasMmcHelper` | [附加条件与持续 Cue](implementations/p004-duration-cue.md) · [属性绑定与参数](implementations/p004-binding-and-ability-param.md) · [效果检查边界](issues/IS002-gas.md#附加施加条件与免疫-cue) |
| 按 Tag 驱散 | `SRemoveEffectWithTags`、`SRemoveEffectFromAscBuffList` | [I006 行为与源码入口](implementations/I006-gas-effect-dispel-tags.md) · [T009 回归](tests/T009-gas-effect-dispel-tags.md) · [原问题](issues/IS002-gas.md#snapshot-dispel) |
| Cue 与事件 | `CueService`、`CueHelper`、`SEventForwarder`、`EventBridgeService` | [运行管线](designs/D011-gas-runtime.md#运行管线) · [源码](implementations/I001-current-source-entrypoints.md#gas-cues-and-events) · [验证](tests/T005-project-verification.md#gas-checks) · [事件订阅问题](issues/IS002-gas.md#事件订阅与转发不一致) |
| 配置与代码生成 | `ConfigModel`、`IConfigLoader`、`LubanConfigLoaderGenerator` | [R003 类型映射](requirements/R003-luban-config-loader-helper-methods.md) · [R004 配置创建 ASC](requirements/R004-runtime-asc-creation-from-luban.md) · [桥接设计](designs/D012-luban-integration.md) · [源码](implementations/I001-current-source-entrypoints.md#config) · [验证](tests/T005-project-verification.md#luban-checks) · [默认配置限制](issues/IS002-gas.md#默认配置与编辑辅助) |
| UPM 发布 | `PackageValidator`、`TransitionalApiScanner` | [发布设计](designs/D013-package-release.md) · [源码](implementations/I001-current-source-entrypoints.md#release) · [发布检查](tests/T005-project-verification.md#release-checks) |

GAS 运行时加固 P0–P3 已合入主分支：[类与方法级实现记录](implementations/gas-runtime-hardening.md) · [专项验收](tests/gas-runtime-hardening.md) · [全仓回归与分发验证](tests/gas-release-verification.md)。补丁版本 GAS `2.2.1` / ECS `0.2.0-pre.2` 尚未发布，配套版本及迁移见 [G001](guides/G001-install-and-release.md#install)。

EmberheartDemo 火球技能、费用与事件：[T027 场景验收](tests/T027-emberheart-fireball.md)。

## 项目工具链

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| Luban | CLI、`Luban.Agent`、`Luban.Mcp`、`Luban.Runtime` | [R005 交付边界](requirements/R005-luban-ai-toolchain.md) · [桥接设计](designs/D012-luban-integration.md) · [工具入口](implementations/I001-current-source-entrypoints.md#config) · [运行时钉定](implementations/I007-luban-runtime-pin.md#nf-组件代码索引) · [经验与验证边界](tests/T005-project-verification.md#luban-checks) · [路径与样例问题](issues/IS003-luban.md) |

## NF.Config

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| 配置与数据包 | `TableModel`、`DataPackRowBinding`、`MemoryDataPackSource`、`ResourcesDataPackSource`、`FileDataPackSource`、`AddressablesDataPackSource` | [R006](requirements/R006-data-pack-config.md) · [D014](designs/D014-data-pack-and-item-storage.md#配置与数据包) · [表运行时](implementations/I008-config-memory-tables.md#nf-组件代码索引) · [Resources](implementations/I009-config-resources-tables.md#nf-组件代码索引) · [File](implementations/I012-config-file-source.md#nf-组件代码索引) · [Addressables](implementations/I014-config-addressables-source.md#nf-组件代码索引) · [正式生成与 Demo](implementations/I011-config-production-onboarding.md#nf-组件代码索引) · [跨领域接入](implementations/I010-config-cross-domain-tables.md#nf-组件代码索引) · [Player 与成本](tests/T016-config-player-probes.md) · [独立审查](implementations/reviews/IR001-config-delivery-review.md) · [全部阶段与证据](plans/P001-data-pack-delivery.md) |

Config 输入校验、注册保护与关闭清理：[P006 任务](plans/P006-config-hardening-and-extension.md) · [I022 实现](implementations/I022-config-implementation.md) · [T026 验收](tests/T026-config-verification.md)。

## NF.GAS.Config

`GasTableConfiguration` 将 NF.Config 合并后的表映射为 GAS 启动定义。`GasConfigOnboardingTools` 负责创建、校验和生成官方空表。纯 C# 注册和 Demo 的 Luban 桥接仍可独立使用。

[官方表映射实现](implementations/gas-config-onboarding-official.md) · [空表与独立宿主验收](tests/gas-config-onboarding-official.md) · [G008 数据包与本地 UPM](guides/G008-config-data-packs.md) · [IS004 分发边界](issues/IS004-development-backlog.md#tooling-and-release)

## 本地化与宽表

| 功能库 | 组件与职责 | 文档 |
|---|---|---|
| `NexusFramework.Localization` | `LocalizationCatalog` 按目标、来源和语言查找文本，处理回退、分表重载与撤销；不依赖 Config。 | [R009 查询与性能](requirements/R009-localization.md) |
| `NexusFramework.LocalizationForConfig` | `WideTableAdapter` 读取合并后的配置宽表，映射语言列并报告孤儿键与覆盖率。 | [R010 宽表适配](requirements/R010-localization-for-config.md) |

## NF.ContentPacks

内容包编排是可选的上层能力。只需要合并配置表时使用 [NF.Config](#nfconfig)；需要统一安排多个包的启停、依赖和资源释放时使用内容包编排器。

| 功能库 | 组件与职责 | 文档 |
|---|---|---|
| `NexusFramework.ContentPacks.Sdk` | `ContentManifest`、`ILocalPackHost` 定义清单、依赖和可撤销的宿主操作，不负责运行时调度。 | [B001 契约与编排](brainstorms/B001-content-pack-model.md#契约与编排) |
| `NexusFramework.ContentPacks` | `LocalPackPlan` 预检依赖与服务冲突；`LocalPackRuntime` 按序挂接、失败回滚、逆序释放；`LocalResourceHost` 管理本地文件资源。 | [候选 R008](brainstorms/B001-content-pack-model.md#候选-r008本地编排与最小-sdk) · [本地资源验收](brainstorms/B001-content-pack-model.md#本地文件资源挂接主树已验) · [交付边界](issues/IS004-development-backlog.md#content-packs) |

Content 本地宿主、发布与性能验证：[T028 独立验收](tests/T028-content-verification.md)。

## NF.Inventory（独立工作树）

物品实例、堆叠、装备、使用预留与容器快照在 `claude/brave-wilson-990281` 工作树验证，尚未合入主树。NF.Config 提供物品定义，不管理库存实例。

[R007 物品与存储](requirements/R007-item-storage.md) · [D014 设计](designs/D014-data-pack-and-item-storage.md#物品与存储) · [IS004 独立验收与规模实测](issues/IS004-development-backlog.md#inventory) · [历史接口审查](designs/reviews/DR001-data-pack-and-item-contracts.md#旧接口审查)

## 历史与替代关系

| 模块 | 旧材料（固定快照，不用于当前接入） | 迁移去向 |
|---|---|---|
| Core | [旧设计与 UML](https://github.com/FengLiuli/NexusFramework/tree/core-v2.0.0/docs/design) · [旧编码说明](https://github.com/FengLiuli/NexusFramework/tree/core-v2.0.0/docs/code) | `CarrierId` 位域等过时描述退出现行文档。架构、索引与身份分别归入 [D010](designs/D010-core-runtime.md) 和 [R011](requirements/R011-identity-system.md)。 |
| GAS | [旧设计 D002](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/design/D002-gas-design.md) · [绑定重构](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/tasks/T002-refactor-binding-model.md) | 运行管线归入 [D011](designs/D011-gas-runtime.md)，源码链接归入 [I001](implementations/I001-current-source-entrypoints.md#gas)。 |
| Luban | [旧桥接 D003](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/design/D003-luban-config-bridge.md) · [工具链 D004](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/design/D004-luban-ai-toolchain.md) · [生成器任务](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/tasks/T003-luban-config-loader-generator.md) | 「Timeline 生成已禁用」等已过时；现行方案见 [D012](designs/D012-luban-integration.md)，工具差异见 [IS003](issues/IS003-luban.md)。 |
| 验证 | [旧测试](https://github.com/FengLiuli/NexusFramework/tree/core-v2.0.0/docs/tests) · [旧进度与基准](https://github.com/FengLiuli/NexusFramework/tree/core-v2.0.0/docs/progress) | 执行证据按原轮次保留，见 [T005](tests/T005-project-verification.md#历史证据)；原治理插件会话不作为当前仓库交付。 |
| 扩展 | [旧计划](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/plans/2026-08-01-001-feat-data-pack-interfaces-plan.md) | 数据包计划以 [P001](plans/P001-data-pack-delivery.md) 为现行入口，不能按历史计划直接开工。 |
