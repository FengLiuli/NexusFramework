# 开发索引

最后编辑版本：2.1.0

Core / GAS `2.1.0` 的服务装配、Carrier/Tag/ID 与 GAS 迁移见 [I002 实现记录](implementations/I002-core-service-composition.md)。这里按库、模块和组件提供入口；交付、验证、已知问题和规划是不同的结论，逐项依据以正文为准。

## NF.Core

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| 架构与消息 | `Architecture`、`ArchitectureFactory` | [初始化与状态归属](designs/D010-core-runtime.md#架构与状态归属) · [源码](implementations/I001-current-source-entrypoints.md#core-architecture) · [验证](tests/T005-project-verification.md#core-checks) · [关闭事件问题](issues/IS001-core.md#关闭后的事件监听) · [R012 内核服务装配与标识（2.1.0）](requirements/R012-core-service-composition.md) · [D015 装配设计初稿](designs/D015-core-service-composition.md#装配与生命周期) |
| Carrier、Trait 与索引 | `CarrierManager`、`DataTrait`、`CarrierIndex`、`CarrierGroupIndex` | [设计](designs/D010-core-runtime.md#carriertrait-与查询索引) · [源码](implementations/I001-current-source-entrypoints.md#core-carrier) · [验证](tests/T005-project-verification.md#core-checks) · [销毁分配问题](issues/IS001-core.md#载体销毁的索引快照分配) · [R012（2.1.0）](requirements/R012-core-service-composition.md) · [R013 ECS Carrier 扩展（未发布）](requirements/R013-ecs-carrier-extension.md) · [D015 读写设计初稿](designs/D015-core-service-composition.md#carrier-两种读写模式) |
| Identity 与 Tag | `IdRegistry`、`KeyIndex`、`CarrierTagService` | [R011 标识边界](requirements/R011-identity-system.md) · [设计](designs/D010-core-runtime.md#identity-与持久化边界) · [源码](implementations/I001-current-source-entrypoints.md#core-identity-and-tags) · [验证](tests/T005-project-verification.md#core-checks) · [来源判重问题](issues/IS001-core.md#重复注册的来源判定) · [R012（2.1.0）](requirements/R012-core-service-composition.md) · [R013（未发布）](requirements/R013-ecs-carrier-extension.md) · [D015 ID 设计初稿](designs/D015-core-service-composition.md#id-域与回收) |
| UPM 发布 | `PackageValidator`、`TransitionalApiScanner` | [发布设计](designs/D013-package-release.md) · [源码](implementations/I001-current-source-entrypoints.md#release) · [发布检查](tests/T005-project-verification.md#release-checks) |

## NF.GAS

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| 架构与 ECS 调度 | `GASArchitecture`、`WorldService` | [设计](designs/D011-gas-runtime.md#架构与数据边界) · [源码](implementations/I001-current-source-entrypoints.md#gas-architecture) · [验证](tests/T005-project-verification.md#gas-checks) · [R012（2.1.0）](requirements/R012-core-service-composition.md) · [R013（未发布）](requirements/R013-ecs-carrier-extension.md) · [D015 GAS 装配初稿](designs/D015-core-service-composition.md#托管回归与-gas-适配) |
| Carrier、Tag 与桥接 | `GASEntityMapModel`、`EcsTagService` | [设计](designs/D011-gas-runtime.md#架构与数据边界) · [源码](implementations/I001-current-source-entrypoints.md#gas-bridge-and-tags) · [验证](tests/T005-project-verification.md#gas-checks) · [ASC 销毁问题](issues/IS002-gas.md#销毁-asc-不级联) · [R013（未发布）](requirements/R013-ecs-carrier-extension.md) · [D015 GAS 装配初稿](designs/D015-core-service-composition.md#托管回归与-gas-适配) |
| Ability 与 Timeline | `AbilityService`、`ALTimelinePlayer` | [运行管线](designs/D011-gas-runtime.md#运行管线) · [源码](implementations/I001-current-source-entrypoints.md#gas-ability-and-timeline) · [验证](tests/T005-project-verification.md#gas-checks) |
| Effect、Attribute 与 MMC | `EffectService`、`AttributeService`、`GasMmcHelper` | [运行管线](designs/D011-gas-runtime.md#运行管线) · [源码](implementations/I001-current-source-entrypoints.md#gas-effects-and-attributes) · [验证](tests/T005-project-verification.md#gas-checks) · [效果检查限制](issues/IS002-gas.md#附加施加条件与免疫-cue) · [R013（未发布）](requirements/R013-ecs-carrier-extension.md) |
| Cue 与事件 | `CueService`、`CueHelper`、`SEventForwarder`、`EventBridgeService` | [运行管线](designs/D011-gas-runtime.md#运行管线) · [源码](implementations/I001-current-source-entrypoints.md#gas-cues-and-events) · [验证](tests/T005-project-verification.md#gas-checks) · [事件订阅问题](issues/IS002-gas.md#事件订阅与转发不一致) |
| 配置与代码生成 | `ConfigModel`、`IConfigLoader`、`LubanConfigLoaderGenerator` | [R003 类型映射](requirements/R003-luban-config-loader-helper-methods.md) · [R004 配置创建 ASC](requirements/R004-runtime-asc-creation-from-luban.md) · [桥接设计](designs/D012-luban-integration.md) · [源码](implementations/I001-current-source-entrypoints.md#config) · [验证](tests/T005-project-verification.md#luban-checks) · [默认配置限制](issues/IS002-gas.md#默认配置与编辑辅助) |
| UPM 发布 | `PackageValidator`、`TransitionalApiScanner` | [发布设计](designs/D013-package-release.md) · [源码](implementations/I001-current-source-entrypoints.md#release) · [发布检查](tests/T005-project-verification.md#release-checks) |

## 项目工具链

| 功能模块 | 组件 | 现行文档 |
|---|---|---|
| Luban | CLI、`Luban.Agent`、`Luban.Mcp` | [R005 交付边界](requirements/R005-luban-ai-toolchain.md) · [桥接设计](designs/D012-luban-integration.md) · [工具入口](implementations/I001-current-source-entrypoints.md#config) · [经验与验证边界](tests/T005-project-verification.md#luban-checks) · [路径与样例问题](issues/IS003-luban.md) |

## 规划扩展

以下模块未定位到可交付实现，不列现行用法或通过结果。

| 范围 | 需求、设计与计划 |
|---|---|
| NF.Config → 配置与数据包 | [R006](requirements/R006-data-pack-config.md) · [拟议接口](designs/D014-data-pack-and-item-storage.md#配置与数据包) · [历史审查](designs/reviews/DR001-data-pack-and-item-contracts.md) · [P001 交付计划](plans/P001-data-pack-delivery.md) |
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
