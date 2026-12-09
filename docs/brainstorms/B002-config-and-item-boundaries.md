# B002 配置与物品的职责边界

## 内容清单

最后编辑版本：2.0.0

| 内容 | 状态 | 依据 |
|---|---|---|
| [配置与物品的边界选择](#已讨论的取舍) | 已完成 | 确认基准：`core-v2.0.0` [数据包 Kickoff][config-kickoff]、[物品 Kickoff][item-kickoff] 与[边界裁决][boundary]，不代表模块交付。 |
| [Luban 多源能力证据](#多源验证如何改变取舍) | 已完成 | 确认基准：`core-v2.0.0` [5.1.0 验证记录][luban]，仅确认该记录中的已验证用例，不含 `string` index、IL2CPP 真机或成本。 |
| [跨模块未决](#未决与触发条件) | 正在进行 | 旧讨论给出候选处置，等待接口、性能及内容包边界的进一步证据；本轮未决定。 |

## 背景与备选

原 Config 开题把「每包一份强类型程序集 + 数字键 + 固定 Resources 目录」当作低成本复用；物品开题则在「复用 GAS 私有 Config」、「物品自带加载器」和「走独立表能力」之间选路，并一度把载体序列化当成库存持久化。随着本体、DLC、mod 要共用一份合并视图，这两组假设会使相同数字标识无法区分新增与覆盖、类型无法互操作，并把内容交付与库存规则混在一起。

## 已讨论的取舍

| 争议 | 历史结论及理由 |
|---|---|
| 复用 GAS 私有配置，还是独立表能力 | 选独立 Config，状态由 Model 持有；物品通过定义 provider 消费表，不依赖 GAS 类型；配置对物品语义无感。Config 未就绪时优先验证内存 provider，而不是维护第二套物品 loader。 |
| 行与内容的身份 | 数字键只在单一来源可用，换命名空间字符串区分同名新增和有意覆盖；不把运行时 CarrierId 当作定义键。Resources 是数据源实现而非组织强制目录；程序集归交付侧，已有表的覆盖使用行 JSON，而非分发同名行类型。 |
| 定义、实例、归属是否共一份存储 | 三者分层：定义只读、实例按 Carrier 粒度持有状态、容器归属走专用索引；每件一实体与「一栈一实例」相比内存成本更高，后一种保留不可堆叠的单件语义。全量 Carrier 优先于冷热分离，是旧规模取舍，不是压测认定。 |
| 逐载体档还是容器快照 | 选按容器批量快照，既符合归属单位，又避免历史基线中的逐载体 JSON 体积/时间代价。物品拥有结构和还原，迁移、槽位、加密及落盘归存档系统。历史性能及门槛归 [D014](../designs/D014-data-pack-and-item-storage.md#历史基线与开工门槛)。 |
| 物品直接跑效果，还是事件桥接 | 选事件桥接，把装备、使用的施效留给 GAS/业务；标签只共享字符串标识，匹配器属适配候选。UI、玩法、场景实体、网络与内容包编排不塞入这两个库；原 15 项专题归属见[历史边界裁决][boundary]。 |

需求只由 [R006](../requirements/R006-data-pack-config.md) 与 [R007](../requirements/R007-item-storage.md) 维护；接口草案见 [D014](../designs/D014-data-pack-and-item-storage.md)，内容包分发与编排见 [B001](B001-content-pack-model.md)。

## 多源验证如何改变取舍

旧验证使用 Luban `5.1.0+df34215d2e22035073d1af83d44e3ac0744dc3b3`，对复制的 Demo 表工程用 Agent/CLI 试验，命令与夹具来源可由[验证快照][luban]复查。

- 多文件、目录或多 sheet 可归同一构建期表，列需一致、主键需唯一；`#` 会独立注册表，数据须在 `dataDir` 内，`input` 不接受通配符和 `@sheet`。`-o` 可按表筛选数据，但代码仍全量生成。未发现 patch 字段；`variant` 是编译期单选，不是覆盖；`json` 是导出方式，不是字段类型。这些限制让运行时整行合并更适合由 Config 负责。
- `cfg.Tables` 启动时即固定表集合与类型并解析引用，分开构造不能跨表容器补全引用，可能静默成 `null`；C# 跨程序集同名生成类型不等价，也不能靠跨程序集 `partial` 补齐。取舍是宿主先定行类型，数据来源延后提交完整行，由合并视图诊断缺引用。
- 尚未证实独立同 schema 产物完全一致、字符串 index/ref/variant、缺表为 `null` 的具体生成 loader 异常、大表合并代价与 IL2CPP 真机行为；旧验证的推断不当作新实现结果。

## 未决与触发条件

- **跨包读档身份**：旧讨论指出懒分配 `TypeId` 与包顺序可能不稳定，快照存完整定义键只能解决定义引用，不自动解决所有 Carrier 存档。内容包通道 B/C 若允许外部类型入档，应先验证现行 Core 行为，再裁定稳定 `typeName`/命名空间或其他迁移方案；其他 Carrier 的 schema 版本及统一存档服务也未决定。
- **标签与效果**：物品定义接口分离已经讨论过；`ITagMatcher`、`IItemEffectTrigger` 仍是可选候选，GAS 数字效果引用如何映射、Core/GAS 标签是否收敛须由相关模块确认，不能假设完成。
- **性能与工具前置**：何时补 Core 缓冲查询、如何验证 A1 恢复、字符串键容量是否调整，以及 Luban 钉版与字符串索引取舍，见 [D014 门槛](../designs/D014-data-pack-and-item-storage.md#数据包开工门槛)；有实测和接口确认后才推进，不按旧 Kickoff 的倾向预设实现结果。

历史依据：[数据包 Kickoff][config-kickoff] · [物品 Kickoff][item-kickoff] · [边界裁决][boundary] · [Luban 多源验证][luban]。

[config-kickoff]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/brainstorms/2026-08-01-data-pack-requirements.md
[item-kickoff]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/brainstorms/2026-11-17-item-storage-requirements.md
[boundary]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/brainstorms/2026-11-17-config-item-boundary-analysis.md
[luban]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/brainstorms/2026-11-17-luban-multi-source-capability.md
