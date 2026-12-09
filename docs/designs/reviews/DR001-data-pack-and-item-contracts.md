# DR001 数据包与物品接口历史审查

## 内容清单

最后编辑版本：2.0.0

| 内容 | 状态 | 依据 |
|---|---|---|
| [旧计划时效性核对](#旧计划时效性核对) | 已完成 | 确认基准：`core-v2.0.0` 保存的 2026-11-17 [计划审查][plan-review]。完成的是旧审查，不是开工门槛。 |
| [旧接口设计审查](#旧接口审查) | 已完成 | 确认基准：`core-v2.0.0` 保存的 2026-11-17 [接口审查][design-review]。完成的是问题识别，不是修复验证。 |
| 新稿评审与实现回归 | 未开始 | [D014](../D014-data-pack-and-item-storage.md) 汇编旧修订；本轮没有重新评审或确认接口，也无实现可回归。 |

## 范围

- `NexusFramework.Config` → 配置与数据包（旧 D006 及其计划）。
- `NexusFramework.Inventory` → 物品定义、归属、查询、操作与存储（旧 D007）。

被审查材料为发布快照中的 [D006][d006]、[D007][d007]、[旧计划][old-plan]。旧审查用 `Framework`／`FrameworkArchitecture` 的 IOC、`ArchitectureFactory`、`CarrierManager`／两类 Carrier 索引、Luban 生成行及四份性能基线交叉核对。现行基础设计见 [D010](../D010-core-runtime.md)、[D012](../D012-luban-integration.md)。本文只归纳旧审查基准与下游处理，不以本轮合稿给架构新决定背书。

## 旧计划时效性核对

[原审查][plan-review] 的结论是：原计划核心路径没有被当时 Core 变更推翻，满足阻塞修订才可进入接口单元；不是已经批准执行。

| 旧编号 | 历史发现与建议 | 本次文档承接，不是关闭证明 |
|---|---|---|
| R-2 | Luban manifest 裸 URL，只有 lock 记 hash；反序列化器等形状依赖生成版本。 | [D014 开工门槛](../D014-data-pack-and-item-storage.md#数据包开工门槛)要求钉定产物基准，仍待落实。 |
| R-4 | Demo 直接构造并固定架构 ID `1`，工厂不知道该 ID 已用；旧构造也不适合直接交给工厂。 | 旧建议先 `ReserveId(1)` 而非重构生命周期，仍需确认和验证。 |
| R-1、R-3 | 旧行号漂移；Luban CLI 已随工具链接入，「缺下载只能手工导入」作废。 | 引用符号与快照；[P001](../../plans/P001-data-pack-delivery.md) 不再把下载列为阻塞。 |
| R-5、R-6 | `TableModel` 注册层缺说明；Resources 示例需可定位。 | 业务层注册；路径由参考源解释，不升格为所有来源的约定。 |
| R-7、R-8 | 旧 GAS 表无 `is_void`、原有数字主键且 GameplayTag 表使用小写 `id`；不能复制其结构作为新表。 | 用规范新建样例表，不改旧 GAS 表。 |

## 旧接口审查

[D006/D007 原记录][design-review] 对 D006 报 4 项 P0、5 项 P1、4 项 P2；对 D007 报 5 项 P0、8 项 P1、6 项 P2。旧结论分别是「修订后可进入 Unit 1」和「先修订再写接口」，非签字验收。以下为阻塞项与容易丢失的接口缺口；原编号保留便于回查。

### D006 注册与表契约

| 旧编号 | 发现与修订方向 |
|---|---|
| P0-1 | 绑定 `packId` 的单例数据源无法为多个包正确寻址；把包标识作为 `Load` 参数，显式源优先，不要求单例。 |
| P0-2 | IOC 按泛型静态类型登记；以具体实现注册后用接口取不到。任意保留的默认 Utility 必须按接口键注册。 |
| P0-3 | 逐包调用立即合并，不会自动排序。应规定调用方升序与拒绝乱序，而非仅声明优先级；批量入口是备选。 |
| P0-4 | Luban 行 readonly，反序列化器检查列；覆盖与反转均为完整行替换。重复键应独立诊断，不混进反序列化失败。 |
| P1/P2 | `Get` 与 `GetOrDefault` 不应同义并存；包级 `AlreadyRegistered` 不放表级；校验实际 JSON 列，不只比较 `Type`；补定位诊断并区分构造异常；统一表/数据名校验，别混用 `cfg.Tables` loader。钉版见旧计划 R-2。 |

### D007 归属与存档契约

| 旧编号 | 发现与修订方向 |
|---|---|
| P0-1 | `CarrierIndex` 双射同值驱逐；无序容器若用 `(容器, -1)` 绑定，只剩一条。仅槽位进槽索引；探测目标槽，定义位置值等值/哈希，失败交换须两侧先校验。 |
| P0-2 | 复合 `ItemLocation` 不是精确 `CarrierId`，容器销毁不会自动清理内嵌引用；服务先解槽位索引，不能交给调用方手写 `Clear`。 |
| P0-3 | `void Destroy` 表达不了拒绝；拆普通与连内容销毁，前者非空返回 `ContainerNotEmpty`。 |
| P0-4 | provider 只拿表名无法取行，需要实际 `ITableReader<TRow>`，读取失败给空 provider 与诊断。 |
| P0-5 | 存档时序仍示范逐载体 JSON，和批量快照决策相反，应由物品产出容器快照、存档层落盘。 |
| P1/P2 | A1 的代码修复不代表 Unity 已验证；耐久优先并入核心 Trait；分组查询会分配，零分配待 Core 支持或明确降级；按定义计数不含所有权；接口键注册、先解绑再绑定、快照恢复返回失败；实例无 `IncludeVoid`，销毁后句柄可能失效；明确 asmdef 硬依赖、`Raw` 逃生口、事件重复/拆合覆盖与枚举变更风险。 |

旧通过事实包括 `CarrierId` 值类型、事件 `struct` 约束、`ITableReader` 不变型、`ReserveId(1)` 存在及 `JsonUtility` 字段限制。旧核对表的一处文字将分组类型误写为不能表达多对一；以其 P0-1 与索引基数为准：**双射 `CarrierIndex`** 不能表达多对一，**分组 `CarrierGroupIndex`** 才适用。旧 D006/D007 的整型键示例不是现行拟议签名；需求修订见 [R006](../../requirements/R006-data-pack-config.md#行键与表约定) 和 [R007](../../requirements/R007-item-storage.md#定义实例与容器)。

## 重新确认的条件

先按 [D014 数据包门槛](../D014-data-pack-and-item-storage.md#数据包开工门槛) 与 [物品门槛](../D014-data-pack-and-item-storage.md#历史基线与开工门槛)准备证据，再评审接口、编译和行为；不能以旧表上的勾选替代本次证据。尤其要分别追踪顺序与来源语义、失败表完整性、槽位生命周期、字符串键成本和 A1 的 Unity 往返。本文没有实际执行这些检查。

[d006]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/design/D006-data-pack-interface-design.md
[d007]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/design/D007-item-storage-interface-design.md
[old-plan]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/plans/2026-08-01-001-feat-data-pack-interfaces-plan.md
[plan-review]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-17-data-pack-plan-review.md
[design-review]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-17-d006-d007-design-review.md
