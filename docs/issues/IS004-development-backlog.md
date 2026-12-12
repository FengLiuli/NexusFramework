# IS004 NF 剩余工作与未交付项

## 内容清单

最后编辑版本：未发布

本页归档已讨论但尚未交付、验收或决策的事项，不代表优先级、排期或开工授权。首批后续安排与验收结果见 [P003](../plans/P003-is004-next-delivery.md)；GAS、Core、ECS、Config 已知问题清零范围、分批顺序与关闭标准见 [P004](../plans/P004-known-issues-closure.md)。各模块已有的 [Core](IS001-core.md)、[GAS](IS002-gas.md) 和 [Luban](IS003-luban.md) 缺陷沿用原条目，不在此重复立项。下表区分能力缺口、验收余项和待裁决设计；后两类不当作已确认的运行时缺陷。

| 内容 | 类别 | 状态 | 依据 |
|---|---|---|---|
| [GAS 官方表格接入](IS002-gas.md#gas-config-onboarding) | 能力缺口 | 首切已合入 | [T024](../tests/T024-p004-integration.md) 已验证 ASC、属性集与属性明细的模板、生成和官方映射；其余 GAS 表尚未覆盖。 |
| [GAS 现行与历史问题复核](#gas-runtime-followup) | 缺陷复核 | 部分完成 | 施加、免疫与持续 Tag 条件已修复并通过 [T023 联验](../tests/T023-is004-gas-config-integration.md)；历史问题仍待逐项复核。 |
| [ECS/GAS 验收收尾](#ecs-acceptance) | 验收余项 | 正在进行 | A–C 已有阶段证据；D 根身份及级联、E 同 tick 即时共享冷却修复已合入并通过 [T024](../tests/T024-p004-integration.md)；E 其余覆盖与 F/G 未结项。 |
| [Core 状态对账与延迟关闭](#core-followup) | 验收余项 | 部分完成 | Core、ECS 与 Config 已有 EditMode 验收；[R012](../requirements/R012-core-service-composition.md) 已按证据回填，仍有验收缺口；旧协调接口退役未验证。 |
| [Inventory 物品与容器](#inventory) | 能力缺口 | 探针通过，正式实现未开始 | 独立工作树 EditMode 5/5，见 [P003](../plans/P003-is004-next-delivery.md)；待在集成基线复验。 |
| [本地化与宽表适配](#localization) | 能力缺口、待裁决 | 未开始 | R009/R010 尚无交付实现；同来源分表替换粒度未定。 |
| [内容包编排、资源与 SDK](#content-packs) | 待裁决 | 未开始 | B001 记录了讨论结论，R008 尚未成文；未开始指正式需求与实现，不否定已有讨论。 |
| [Luban 团队工具与正式分发](#tooling-and-release) | 验收余项、待裁决 | 未开始 | R005 的跨机器及全量工具验收缺证据；Config 已按 P001 源码结项，安装即用的包交付另待决定。 |

## 范围与结项边界

- NF.Core → 架构与消息、Carrier/索引、Identity
- NF.ECS → ECS 后端、批次与快照、规模与持久引用
- NF.GAS → 战斗管线、Demo、配置接入与编辑器
- NF.Config → GAS 官方接入、生成能力与分发
- 规划扩展 → Inventory、Localization、LocalizationForConfig、内容包分发与编排
- 项目工具链 → Luban、UPM 与新宿主验证

以当前未发布工作区及下列记录为准；涉及历史缺陷的实际影响须在对应版本复核。[P001](../plans/P001-data-pack-delivery.md) 已按调整范围完成；IL2CPP 对照按决定舍弃，未执行，不从本表恢复为待办。[P002](../plans/P002-core-service-composition-fix.md) 的四个里程碑已有验收，不因其他文档状态滞后而重开。

<a id="gas-runtime-followup"></a>

## GAS 现行与历史问题复核

[效果施加、免疫与持续条件](IS002-gas.md#snapshot-effect-tag-conditions)已切换为生产 `BattleTags`，保留旧宿主路径；[独立专项](../tests/gas-effect-tag-conditions-baseline.md)覆盖各条件正反例，[T023](../tests/T023-is004-gas-config-integration.md)记录合入后的 EditMode 联验。此结论与 [T009 的按 Tag 驱散](../tests/T009-gas-effect-dispel-tags.md)独立。计时器、ASC 回收、事件订阅和 Demo 数值等历史问题按 [IS002](IS002-gas.md) 原条目在目标发布版或新工作区复核，复现后再确定是否仍适用；不要把旧路径的问题直接套到现行后端。旧导出等待、示例缺运行逻辑与部分多态参数未解包仍在 [IS003](IS003-luban.md) 跟踪。

<a id="ecs-acceptance"></a>

## ECS/GAS 验收收尾

[T007](../tests/T007-ecs-carrier-foundation.md) 已记录独立 ECS 后端、A–C 及生产 GAS 单／多属性集的通过证据。按 [R013 的分片](../requirements/R013-ecs-carrier-extension.md#交付切片)复核 D/E 的根实体、级联清理、同帧冲突及完整玩法／配置覆盖；验收空白和要求文档的旧状态分开记录。F/G 仍需确定代表负载和预算、是否纳入战斗过程、稳定引用恢复与旧档边界，并收集物品／战斗单独及并行的实测。约 50 万实例是需求分析时的目标，不是实测容量；容器批量读档取证依赖符合 [R007](../requirements/R007-item-storage.md#快照与规模) 的恢复链路。

<a id="core-followup"></a>

## Core 状态对账与延迟关闭

[P002](../plans/P002-core-service-composition-fix.md) 与 [T006](../tests/T006-core-service-composition-fix.md#m4-verification)已有通过结果；[R012](../requirements/R012-core-service-composition.md) 已区分已验证与部分验证。既有 GAS Demo 火球数值已通过 [T024](../tests/T024-p004-integration.md)，共同读写的其他引用边界和公开 API 迁移完整性仍需核对，不默认需要再改一次实现。关闭事件、重复注册来源判定和销毁索引分配沿用 [IS001](IS001-core.md)；标识性能边界见 [R011](../requirements/R011-identity-system.md)。

[D017](../designs/D017-architecture-deferred-shutdown.md) 的 Core 首切、ECS 成批通知和 Config 整包注册保护已有 EditMode 证据，分别见 [T019](../tests/T019-core-deferred-shutdown.md)、[T021](../tests/T021-ecs-deferred-shutdown.md) 与 [T022](../tests/T022-config-deferred-shutdown.md)；[T023](../tests/T023-is004-gas-config-integration.md) 记录合入后的回归。[T018](../tests/T018-core-deferred-shutdown-probe.md) 仍仅是旧行为对照。公开协调接口的退役与独立宿主兼容尚未验收。

<a id="inventory"></a>

## Inventory 物品与容器

[R007](../requirements/R007-item-storage.md) 和 [D014](../designs/D014-data-pack-and-item-storage.md#物品与存储) 定义了边界；Config 的物品定义验证不等于有 Inventory。尚需物品实例、堆叠、容器与槽位、移动及装备／使用事件、容器快照往返与坏档拒绝；索引缓冲、词条拆分及实际负载仍需验证。保留全量 Carrier 与容器批量快照方向。基础背包不以 GAS 表格迁移为前置；装备与使用通过事件联接战斗，不让 Inventory 直接依赖 GAS。

<a id="localization"></a>

## 本地化与宽表适配

[R009](../requirements/R009-localization.md) 的目标分链、查找和回退，以及 [R010](../requirements/R010-localization-for-config.md) 的宽表读入、孤儿键与覆盖率，目前都只有需求。先裁决同来源分表能并存还是整来源替换；核心不依赖 Config，宽表适配才同时依赖核心和 Config。Demo 的私有文本文件不代表两库交付。

<a id="content-packs"></a>

## 内容包编排、资源与 SDK

[B001](../brainstorms/B001-content-pack-model.md#未决与-r008) 的四元组、Bundle 和 SDK 分工是讨论结果，R008 仍待成文。清单、版本兼容、依赖与启停、注册顺序、服务裁决、资源与本地化挂接、失败汇总都待决定；保留不装编排器也能使用各库的路径。Config 的 Addressables 表数据源不是资源子包／Catalog 的生命周期管理；远程或热更、运行期代码包与完整 Assets 分发不是现有交付承诺。

<a id="tooling-and-release"></a>

## Luban 团队工具与正式分发

[R005](../requirements/R005-luban-ai-toolchain.md#交付边界待裁决) 尚待决定项目级 Skill/MCP 是否随团队交付，并补真实错误输入、schema、生成对照和跨机器接入；本机可用不等于可分发。[G008](../guides/G008-config-data-packs.md) 的 Config 是源码交付，若要求 UPM 安装即用，需确定 Config 包、GAS 官方依赖与版本组合、模板随包路径，验证干净宿主与旧项目迁移。未决定发布方式和版本，不预设发布或排期。
