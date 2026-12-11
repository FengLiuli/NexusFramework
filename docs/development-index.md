# 开发索引

最后编辑版本：未发布

未发布工作区的服务分层、域授权和 Carrier 分域见 [D015](designs/D015-core-service-composition.md)、[I003](implementations/I003-core-service-composition-fix.md)及 [T006](tests/T006-core-service-composition-fix.md#m4-verification)。Core / GAS `2.1.0` 的历史实现仍见 [I002](implementations/I002-core-service-composition.md)。里程碑与接续范围见 [P002 修复计划](plans/P002-core-service-composition-fix.md)。交付、验证、已知问题和规划按正文区分。

手册改写的范围与接入入口见 [I005](implementations/I005-developer-guides.md)，示例主流程实际执行记录见 [T008](tests/T008-developer-guides.md)。跨模块未交付、待验证与待裁决项见 [IS004 剩余工作](issues/IS004-development-backlog.md)；已知缺陷以各模块的原问题条目为准。

## NF.Core

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| 架构与消息 | `Architecture`、`ArchitectureFactory` | [D015 装配与生命周期](designs/D015-core-service-composition.md#装配与生命周期) · [装配源码](implementations/I003-core-service-composition-fix.md#架构与装配) · [工厂源码](implementations/I001-current-source-entrypoints.md#core-architecture) · [R012](requirements/R012-core-service-composition.md) · [关闭事件问题](issues/IS001-core.md#关闭后的事件监听) · [D016 派发与关闭（拟）](designs/D016-ecs-carrier-snapshot.md#关闭与故障) |
| Carrier、Trait 与索引 | `BaseCarrierService`、`BaseCarrierModel`、`CarrierIndex`、`CarrierGroupIndex` | [D015 实例分域](designs/D015-core-service-composition.md#carrier-实例按类型分域) · [读写契约](designs/D015-core-service-composition.md#carrier-两种读写模式) · [Carrier 源码](implementations/I003-core-service-composition-fix.md#carriertrait-与批次) · [索引源码](implementations/I001-current-source-entrypoints.md#core-carrier) · [R013 ECS Carrier 扩展](requirements/R013-ecs-carrier-extension.md) · [销毁分配问题](issues/IS001-core.md#载体销毁的索引快照分配) |
| Identity 与 Tag | `IDService`、`IDModel`、`BaseTagService`、`BaseTagModel` | [D015 ID 域与回收](designs/D015-core-service-composition.md#id-域与回收) · [ID 源码](implementations/I003-core-service-composition-fix.md#id) · [Tag 源码](implementations/I003-core-service-composition-fix.md#tag-与-mmc) · [R011 标识边界](requirements/R011-identity-system.md) · [来源判重问题](issues/IS001-core.md#重复注册的来源判定) |
| UPM 发布 | `PackageValidator`、`TransitionalApiScanner` | [发布设计](designs/D013-package-release.md) · [源码](implementations/I001-current-source-entrypoints.md#release) · [发布检查](tests/T005-project-verification.md#release-checks) |

## NF.ECS

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| World 与 ECS 执行 | `ECSRuntimeService` | [R013 库职责](requirements/R013-ecs-carrier-extension.md#库职责与依赖方向) · [D016 包边界与装配](designs/D016-ecs-carrier-snapshot.md#包边界与装配) · [切片 A 源码](implementations/I004-ecs-carrier-foundation.md#worldcarrier-与-trait) · [切片 A 验收](tests/T007-ecs-carrier-foundation.md#执行结果) |
| ECS Carrier、Trait 与索引 | `ECSCarrierService` | [R013 独立后端](requirements/R013-ecs-carrier-extension.md#独立后端与通用数据能力) · [D016 实例、Trait 与 Tag](designs/D016-ecs-carrier-snapshot.md#实例trait-与-tag) · [切片 A 源码](implementations/I004-ecs-carrier-foundation.md#worldcarrier-与-trait) · [切片 A 验收](tests/T007-ecs-carrier-foundation.md#执行结果) |
| 通用属性、规则与 Tag | `ECSCarrierService`、`ECSTagService` | [R013 通用数据能力](requirements/R013-ecs-carrier-extension.md#独立后端与通用数据能力) · [D016 实例、Trait 与 Tag](designs/D016-ecs-carrier-snapshot.md#实例trait-与-tag) · [A–B 存储与规则](implementations/I004-ecs-carrier-foundation.md#属性规则与来源-tag) · [切片 B 验收](tests/T007-ecs-carrier-foundation.md#切片-b-验收) |
| 批次与快照 | `ECSRuntimeService`、`CarrierSnapshot` | [R013 读写可见性](requirements/R013-ecs-carrier-extension.md#读写可见性) · [D016 批次执行](designs/D016-ecs-carrier-snapshot.md#批次执行与回执) · [切片 C 实现](implementations/I004-ecs-carrier-foundation.md#生产批次与快照) · [切片 C 验收](tests/T007-ecs-carrier-foundation.md#切片-c-验收) |

## NF.GAS

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| 架构与 ECS 调度 | `GASArchitecture`、`WorldService` | [D015 GAS 装配](designs/D015-core-service-composition.md#托管回归与-gas-适配) · [装配源码](implementations/I003-core-service-composition-fix.md#gas-装配与-tag) · [World 源码](implementations/I001-current-source-entrypoints.md#gas-architecture) · [R012](requirements/R012-core-service-composition.md) · [R013](requirements/R013-ecs-carrier-extension.md) |
| Carrier、Tag 与桥接 | `GASEntityMapModel`、`EcsTagService` | [映射源码](implementations/I001-current-source-entrypoints.md#gas-bridge-and-tags) · [Tag 域源码](implementations/I003-core-service-composition-fix.md#gas-装配与-tag) · [M4 回归](tests/T006-core-service-composition-fix.md#m4-verification) · [ASC 销毁问题](issues/IS002-gas.md#销毁-asc-不级联) · [R013](requirements/R013-ecs-carrier-extension.md) |
| Ability 与 Timeline | `AbilityService`、`ALTimelinePlayer` | [运行管线](designs/D011-gas-runtime.md#运行管线) · [源码](implementations/I001-current-source-entrypoints.md#gas-ability-and-timeline) · [验证](tests/T005-project-verification.md#gas-checks) |
| Effect、Attribute 与 MMC | `EffectService`、`AttributeService`、`GasMmcHelper` | [运行管线](designs/D011-gas-runtime.md#运行管线) · [源码](implementations/I001-current-source-entrypoints.md#gas-effects-and-attributes) · [验证](tests/T005-project-verification.md#gas-checks) · [效果检查限制](issues/IS002-gas.md#附加施加条件与免疫-cue) · [R013（未发布）](requirements/R013-ecs-carrier-extension.md) |
| 按 Tag 驱散 | `SRemoveEffectWithTags`、`SRemoveEffectFromAscBuffList` | [I006 行为与源码入口](implementations/I006-gas-effect-dispel-tags.md) · [T009 回归](tests/T009-gas-effect-dispel-tags.md) · [原问题](issues/IS002-gas.md#snapshot-dispel) |
| Cue 与事件 | `CueService`、`CueHelper`、`SEventForwarder`、`EventBridgeService` | [运行管线](designs/D011-gas-runtime.md#运行管线) · [源码](implementations/I001-current-source-entrypoints.md#gas-cues-and-events) · [验证](tests/T005-project-verification.md#gas-checks) · [事件订阅问题](issues/IS002-gas.md#事件订阅与转发不一致) |
| 配置与代码生成 | `ConfigModel`、`IConfigLoader`、`LubanConfigLoaderGenerator` | [R003 类型映射](requirements/R003-luban-config-loader-helper-methods.md) · [R004 配置创建 ASC](requirements/R004-runtime-asc-creation-from-luban.md) · [桥接设计](designs/D012-luban-integration.md) · [源码](implementations/I001-current-source-entrypoints.md#config) · [验证](tests/T005-project-verification.md#luban-checks) · [默认配置限制](issues/IS002-gas.md#默认配置与编辑辅助) |
| UPM 发布 | `PackageValidator`、`TransitionalApiScanner` | [发布设计](designs/D013-package-release.md) · [源码](implementations/I001-current-source-entrypoints.md#release) · [发布检查](tests/T005-project-verification.md#release-checks) |

## 项目工具链

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| Luban | CLI、`Luban.Agent`、`Luban.Mcp`、`Luban.Runtime` | [R005 交付边界](requirements/R005-luban-ai-toolchain.md) · [桥接设计](designs/D012-luban-integration.md) · [工具入口](implementations/I001-current-source-entrypoints.md#config) · [运行时钉定](implementations/I007-luban-runtime-pin.md#nf-组件代码索引) · [经验与验证边界](tests/T005-project-verification.md#luban-checks) · [路径与样例问题](issues/IS003-luban.md) |

## NF.Config

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| 配置与数据包 | `TableModel`、`DataPackRowBinding`、`MemoryDataPackSource`、`ResourcesDataPackSource`、`FileDataPackSource`、`AddressablesDataPackSource` | [R006](requirements/R006-data-pack-config.md) · [D014](designs/D014-data-pack-and-item-storage.md#配置与数据包) · [表运行时](implementations/I008-config-memory-tables.md#nf-组件代码索引) · [Resources](implementations/I009-config-resources-tables.md#nf-组件代码索引) · [File](implementations/I012-config-file-source.md#nf-组件代码索引) · [Addressables](implementations/I014-config-addressables-source.md#nf-组件代码索引) · [正式生成与 Demo](implementations/I011-config-production-onboarding.md#nf-组件代码索引) · [跨领域接入](implementations/I010-config-cross-domain-tables.md#nf-组件代码索引) · [Player 与成本](tests/T016-config-player-probes.md) · [独立审查](implementations/reviews/IR001-config-delivery-review.md) · [全部阶段与证据](plans/P001-data-pack-delivery.md) |

## 规划扩展

以下模块未定位到可交付实现，不列现行用法或交付通过结果。

| 范围 | 需求、设计与计划 |
|---|---|
| 物品与存储 → 物品实例与容器 | [R007](requirements/R007-item-storage.md) · [拟议接口](designs/D014-data-pack-and-item-storage.md#物品与存储) · [历史审查](designs/reviews/DR001-data-pack-and-item-contracts.md#旧接口审查) |
| Localization → 查找与回退 | [R009](requirements/R009-localization.md) |
| LocalizationForConfig → 宽表适配 | [R010](requirements/R010-localization-for-config.md) |
| 内容包 → 分发与宿主编排 | 正式需求尚未成文，参见[想法列表](brainstorm-index.md)中的内容包讨论。 |

## 历史与替代关系

| 模块 | 旧材料（固定快照，不用于当前接入） | 迁移去向 |
|---|---|---|
| Core | [旧设计与 UML](https://github.com/FengLiuli/NexusFramework/tree/core-v2.0.0/docs/design) · [旧编码说明](https://github.com/FengLiuli/NexusFramework/tree/core-v2.0.0/docs/code) | `CarrierId` 位域等过时描述退出现行文档。架构、索引与身份分别归入 [D010](designs/D010-core-runtime.md) 和 [R011](requirements/R011-identity-system.md)。 |
| GAS | [旧设计 D002](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/design/D002-gas-design.md) · [绑定重构](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/tasks/T002-refactor-binding-model.md) | 运行管线归入 [D011](designs/D011-gas-runtime.md)，源码链接归入 [I001](implementations/I001-current-source-entrypoints.md#gas)。 |
| Luban | [旧桥接 D003](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/design/D003-luban-config-bridge.md) · [工具链 D004](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/design/D004-luban-ai-toolchain.md) · [生成器任务](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/tasks/T003-luban-config-loader-generator.md) | 「Timeline 生成已禁用」等已过时；现行方案见 [D012](designs/D012-luban-integration.md)，工具差异见 [IS003](issues/IS003-luban.md)。 |
| 验证 | [旧测试](https://github.com/FengLiuli/NexusFramework/tree/core-v2.0.0/docs/tests) · [旧进度与基准](https://github.com/FengLiuli/NexusFramework/tree/core-v2.0.0/docs/progress) | 执行证据按原轮次保留，见 [T005](tests/T005-project-verification.md#历史证据)；原治理插件会话不作为当前仓库交付。 |
| 扩展 | [旧计划](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/plans/2026-08-01-001-feat-data-pack-interfaces-plan.md) | 数据包计划以 [P001](plans/P001-data-pack-delivery.md) 为现行入口，不能按历史计划直接开工。 |
