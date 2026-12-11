# IS004 NF 剩余工作与未交付项

## 内容清单

最后编辑版本：未发布

本页归档已讨论但尚未交付、验收或决策的事项，不代表优先级、排期或开工授权。各模块已有的 [Core](IS001-core.md)、[GAS](IS002-gas.md) 和 [Luban](IS003-luban.md) 缺陷沿用原条目，不在此重复立项。下表区分能力缺口、验收余项和待裁决设计；后两类不当作已确认的运行时缺陷。

| 内容 | 类别 | 状态 | 依据 |
|---|---|---|---|
| [GAS 官方表格接入](IS002-gas.md#gas-config-onboarding) | 能力缺口 | 未开始 | 新项目没有 GAS 自有空表、Editor 创建入口和官方 NF.Config 接入；已有问题归 IS002/IS003。 |
| [GAS 现行与历史问题复核](#gas-runtime-followup) | 缺陷复核 | 未开始 | 现行旧 Tag 查询与历史版本问题需分开；按 Tag 驱散已验证，不重复列入。 |
| [ECS/GAS 验收收尾](#ecs-acceptance) | 验收余项 | 正在进行 | R013 A–C 和 GAS 单／多属性集已有阶段证据，完整 D/E 对账及 F/G 尚未结论。 |
| [Core 状态对账与延迟关闭](#core-followup) | 验收余项 | 正在进行 | P002 已结项；D017 有首切实现记录，既有 T018 是旧行为探针，不验收新契约。 |
| [Inventory 物品与容器](#inventory) | 能力缺口 | 未开始 | R007 已有需求，尚无交付实现与验收。 |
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

[现行效果施加、免疫与持续条件](IS002-gas.md#snapshot-effect-tag-conditions)仍使用旧 Tag 查询，是已定位但未修复的现行问题。需要按当前快照路径做各条件的正反例，不能以 [T009 的按 Tag 驱散](../tests/T009-gas-effect-dispel-tags.md)代替。计时器、ASC 回收、事件订阅和 Demo 数值等历史问题按 [IS002](IS002-gas.md) 原条目在目标发布版或新工作区复核，复现后再确定是否仍适用；不要把旧路径的问题直接套到现行后端。旧导出等待、示例缺运行逻辑与部分多态参数未解包仍在 [IS003](IS003-luban.md) 跟踪。

<a id="ecs-acceptance"></a>

## ECS/GAS 验收收尾

[T007](../tests/T007-ecs-carrier-foundation.md) 已记录独立 ECS 后端、A–C 及生产 GAS 单／多属性集的通过证据。按 [R013 的分片](../requirements/R013-ecs-carrier-extension.md#交付切片)复核 D/E 的根实体、级联清理、同帧冲突及完整玩法／配置覆盖；验收空白和要求文档的旧状态分开记录。F/G 仍需确定代表负载和预算、是否纳入战斗过程、稳定引用恢复与旧档边界，并收集物品／战斗单独及并行的实测。约 50 万实例是需求分析时的目标，不是实测容量；容器批量读档取证依赖符合 [R007](../requirements/R007-item-storage.md#快照与规模) 的恢复链路。

<a id="core-followup"></a>

## Core 状态对账与延迟关闭

[P002](../plans/P002-core-service-composition-fix.md) 与 [T006](../tests/T006-core-service-composition-fix.md#m4-verification)已有通过结果；[R012](../requirements/R012-core-service-composition.md) 尚有未回填状态，需逐项核对证据，不默认需要再改一次实现。关闭事件、重复注册来源判定和销毁索引分配沿用 [IS001](IS001-core.md)；标识性能边界见 [R011](../requirements/R011-identity-system.md)。

[B004](../brainstorms/B004-architecture-deferred-shutdown.md) 的关闭收拢已形成 [D017](../designs/D017-architecture-deferred-shutdown.md)，[I016](../implementations/I016-core-deferred-shutdown.md) 记录 Core 首切实现，但 [T018](../tests/T018-core-deferred-shutdown-probe.md) 仅观测旧行为。后续须对实际首切验收，并核对 ECS 成批通知与 Config 注册保护；覆盖嵌套回调、异常退出、待完成回执和清理时序后，再决定如何收敛公开协调接口。不能把“已记录首切”记成“已验收”。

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
