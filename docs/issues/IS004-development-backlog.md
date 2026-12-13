# IS004 NF 剩余工作与未交付项

## 内容清单

2026-12-13 更新：**未全部结项，未发布。** [T025 主树联验](../tests/T025-p004-binding-cue-bridge.md) 全量 764/765，补齐测试宿主属性集注册后工作流 4/4，Explicit 单跑 1/1。按完整名取最后一次结果为 **766/766**，不是单轮全绿。库存独立树及本地 UPM 分开记录，不累加。

主树专项：ConfigLoader 9（含运行时 Cue/MMC、两种 JSON 重载）、ConfigWorkflow 4、GasChoice 6、生产 GAS 53（含附加施加条件 6）、Demo 7、外部 ECS 宿主 3、内容包 14、本地化目录 6、PersistentAllocation 16（ECS 6、GAS 10）均通过。后者不能排除退出清理阶段泄漏，警告仍未归属；[批处理退出调查](../plans/P004-known-issues-closure.md#复核结果与下一批入口)暂停。

本页归档已讨论但尚未交付、验收或决策的事项，不代表优先级、排期或开工授权。首批后续安排与验收结果见 [P003](../plans/P003-is004-next-delivery.md)；GAS、Core、ECS、Config 已知问题清零范围、分批顺序与关闭标准见 [P004](../plans/P004-known-issues-closure.md)。各模块已有的 [Core](IS001-core.md)、[GAS](IS002-gas.md) 和 [Luban](IS003-luban.md) 缺陷沿用原条目，不在此重复立项。下表区分能力缺口、验收余项和待裁决设计；后两类不当作已确认的运行时缺陷。

| 内容 | 类别 | 状态 | 依据 |
|---|---|---|---|
| [GAS 官方表格接入](IS002-gas.md#gas-config-onboarding) | 工作区扩展 | 11 表已验 | [独立宿主](../tests/gas-config-onboarding-official.md) 22 空工作簿、正式生成、覆盖与缺引用；仅覆盖已映射的战斗语义。 |
| [GAS 现行与历史问题复核](#gas-runtime-followup) | 缺陷复核 | 部分完成 | [R004](../requirements/R004-runtime-asc-creation-from-luban.md) 的真实移动与编程式 Demo 分验，旧发布版不追认。 |
| [ECS/GAS 验收收尾](#ecs-acceptance) | 验收余项 | 分项验证 | [T024](../tests/T024-p004-integration.md)、[T025](../tests/T025-p004-binding-cue-bridge.md)、[R013](../requirements/R013-ecs-carrier-extension.md)；库存混合负载在独立树测量。 |
| [Core 状态对账与延迟关闭](#core-followup) | 兼容性 | 部分完成 | 保留旧协调接口；[独立宿主](../tests/gas-config-onboarding-official.md) 非友元 Core 和 Core + ECS 均在默认与无图形模式下退出超时。历史 API 已交叉编译四版，未覆盖全部外部消费者。 |
| [Inventory 物品与容器](#inventory) | 独立交付 | 未合入 | 正式服务、装备使用、v2 快照及 50 万负载均在独立树。 |
| [本地化与宽表适配](#localization) | 工作区实现 | 功能已验 | 来源整语言替换与分表独立重载并存，性能单列。 |
| [内容包编排、资源与 SDK](#content-packs) | 本地候选 | 14/14 | [B001](../brainstorms/B001-content-pack-model.md) 记录真实宿主验收；不等于 SDK 已发行。 |
| [Luban 团队工具与正式分发](#tooling-and-release) | 工具链 | 本机已验 | 两套路径生成的 101 份产物均与主树一致；第二台机器和正式分发未验。 |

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

[效果施加、免疫与持续条件](IS002-gas.md#snapshot-effect-tag-conditions)已切换为生产 `BattleTags`，保留旧宿主路径；[独立专项](../tests/gas-effect-tag-conditions-baseline.md)覆盖各条件正反例，[T023](../tests/T023-is004-gas-config-integration.md)记录合入后的 EditMode 联验。此结论与 [T009 的按 Tag 驱散](../tests/T009-gas-effect-dispel-tags.md)独立。计时器、ASC 回收、事件订阅和 Demo 数值等历史问题按 [IS002](IS002-gas.md) 原条目在目标发布版或新工作区复核，复现后再确定是否仍适用；不要把旧路径的问题直接套到现行后端。Demo 导出路径与等待已调整，技能逻辑嵌套参数见 T025；示例运行逻辑和其他多态类型仍在 [IS003](IS003-luban.md) 跟踪。

<a id="ecs-acceptance"></a>

## ECS/GAS 验收收尾

[T007](../tests/T007-ecs-carrier-foundation.md) 已记录独立 ECS 后端、A–C 及生产 GAS 单／多属性集的通过证据。按 [R013 的分片](../requirements/R013-ecs-carrier-extension.md#交付切片)复核 D/E 的根实体、级联清理、同帧冲突及完整玩法／配置覆盖；验收空白和要求文档的旧状态分开记录。F 的混合负载见[库存](#inventory)，预算尚未裁决；G 新档非战斗引用恢复通过 4/4，覆盖重排、旧版拒绝、销毁和枚举重入复用，不承诺旧战斗档迁移。Inventory 独立树已用 [R007](../requirements/R007-item-storage.md#快照与规模) 单容器 v1 路径实测 500 × 1000 物品：重复解码同一内存模板并恢复用时 14.902 秒，GC 后托管增量 661.19 MiB，编辑器工作集增量 729.56 MiB（两者不相加）。见该树 `Logs/r013f-500k.log`；不含磁盘、Player 或战斗并行，不是容量上限。

<a id="core-followup"></a>

## Core 状态对账与延迟关闭

[P002](../plans/P002-core-service-composition-fix.md) 与 [T006](../tests/T006-core-service-composition-fix.md#m4-verification)已有通过结果；[R012](../requirements/R012-core-service-composition.md) 已区分已验证与部分验证。既有 GAS Demo 火球数值已通过 [T024](../tests/T024-p004-integration.md)，共同读写的其他引用边界和公开 API 迁移完整性仍需核对，不默认需要再改一次实现。关闭事件、重复注册来源判定和销毁索引分配沿用 [IS001](IS001-core.md)；标识性能边界见 [R011](../requirements/R011-identity-system.md)。

[D017](../designs/D017-architecture-deferred-shutdown.md) 的 Core 首切、ECS 成批通知和 Config 整包注册保护已有 EditMode 证据，分别见 [T019](../tests/T019-core-deferred-shutdown.md)、[T021](../tests/T021-ecs-deferred-shutdown.md) 与 [T022](../tests/T022-config-deferred-shutdown.md)；[T023](../tests/T023-is004-gas-config-integration.md) 记录合入后的回归。[T018](../tests/T018-core-deferred-shutdown-probe.md) 仍仅是旧行为对照。非友元 ECS 宿主在主树通过 3/3，但不代替独立包退出验收；公开协调接口尚未退役。

<a id="inventory"></a>

## Inventory 物品与容器

[R007](../requirements/R007-item-storage.md) 和 [D014](../designs/D014-data-pack-and-item-storage.md#物品与存储) 定义了边界；Config 的物品定义验证不等于有 Inventory。独立工作树 `refs/heads/claude/brave-wilson-990281` 在 `a2cbd4e` 上扩展正式服务：堆叠、槽位、移动、装备/卸下、使用、索引缓冲、v2 耐久和有序词条往返及坏档拒绝。最新独立树已支持同质拆并、单件预留确认，保留旧 `Use`。`Logs/is004-reservation.xml` 89/89，进程退出码 0，未合入。此前第 8 轮 66/66（`Logs/is004-demo8.process.json`，退出码 0）不累加。带状态堆不自动补堆；只接受约定编码和严格 v1 补值，不承诺任意旧档迁移。`Logs/is004-ext-reviewed.xml` 140/140；`Logs/r013f-mixed-500k-repeat.xml` 50 万库存批量加载 14.422 秒，32 角色 3 tick 的战斗每波中位数从 11.7074 到 9.6223 ms。固定顺序、同线程分宿主穿插，计时不含库存操作，不能判为加速。独立树 `Logs/is004-demo6.xml` 66/66：Resources 双包覆盖、装备/卸下力量 10→13→10、三件药水生命 40→55、恢复装备不重放用药；战斗拒绝不回滚已提交的库存扣量。内存源 10000 行单轮加载 119.6522 ms，逐行查键校验共 3.3641 ms，不是万行 Excel 导出。见独立树 `docs/tests/IS004-inventory-first-slice.md`。保留全量 Carrier 与容器批量快照方向。基础背包不以 GAS 表格迁移为前置；装备与使用通过事件联接战斗，不让 Inventory 直接依赖 GAS。

<a id="localization"></a>

## 本地化与宽表适配

[R009](../requirements/R009-localization.md) 独立实现语言链、来源优先级和回退。[R010](../requirements/R010-localization-for-config.md) 通过 Config 合并视图读宽表，报告孤儿、待校验和覆盖率。保留按来源和语言整份替换；分表使用来源内独立表键，同来源跨表冲突拒绝整表，原视图不变。

<a id="content-packs"></a>

## 内容包编排、资源与 SDK

[B001](../brainstorms/B001-content-pack-model.md) 已记录本地 R008 候选范围。工作区实现版本/依赖预检、服务裁决、顺序挂接、失败回滚与反序释放，验证真实配置、文本及本地文件流；SDK 契约尚未打包发行。保留不装编排器也能使用各库的路径。Config 的 Addressables 表数据源不是资源子包／Catalog 的生命周期管理；远程或热更、运行期代码包与完整 Assets 分发不是现有交付承诺。

<a id="tooling-and-release"></a>

## Luban 团队工具与正式分发

[R005](../requirements/R005-luban-ai-toolchain.md#交付边界待裁决) 已在两份隔离副本验证真实坏输入、schema、stdio MCP 和生成对照；团队 Skill/MCP 分发和跨机器接入仍未验。本地预发布 Core `2.1.3-pre.1` 与 ECS、GAS 的依赖声明已对齐，源码宿主与本地 UPM 分开记账，见[独立宿主记录](../tests/gas-config-onboarding-official.md)。

现行安装入口见 [D013](../designs/D013-package-release.md#工作区本地安装)：六个功能包加纯依赖 All，本机 `AllCache` 联装探针退出 0，库存仍从独立树引用，未合入。GAS.Config、LocalizationForConfig 和 Config.Addressables 是包内可选程序集，不是独立安装项。[T025 主树迁移专项](../tests/T025-p004-binding-cue-bridge.md#2026-12-13-六包收拢后主树专项) 发现 769 项，选跑 346/346 通过；不与迁移前的 766 项累加。

[G008 本地 UPM](../guides/G008-config-data-packs.md#本地-upm-安装未发布)：GAS 单装 1/1、Config 单装 48/48，两个进程均超时；GAS 与 Config 联装常规 19 通过、Explicit 1/1，均退出 0。整批未签收，未覆盖本轮安装 Addressables 的正向路径。跨机器安装和旧项目迁移未验。未决定发布方式和版本，不预设发布或排期。
