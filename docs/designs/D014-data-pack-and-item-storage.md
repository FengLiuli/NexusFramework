# D014 配置数据包与物品存储设计

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [配置与数据包接口](#配置与数据包) | 已完成 | 未发布工作区：M1 接口取舍已定稿；绑定证据见 [T010](../tests/T010-config-m1-readiness.md)。完成的是设计，不是 M1 全部开工条件。 |
| [物品与存储接口](#物品与存储) | 正在进行 | 汇入 `core-v2.0.0` 的 [D007][d007]、R007 与历史审查修订，拟议接口尚未重新评审。 |
| [全量 Carrier 与批量快照的取舍](#历史基线与开工门槛) | 已完成 | 确认基准：`core-v2.0.0` [D007 §四、§七][d007] 与[性能分析 §五][perf]，是历史决策而非容量验收。 |
| 配置实现与验收 | 已完成 | 未发布工作区：独立 Config 已按 [P001 本期范围](../plans/P001-data-pack-delivery.md#验收追踪)结项；本期未验证 IL2CPP。 |
| 物品实现与验收 | 未开始 | 尚无物品模块源码入口。 |

## 范围

- `NexusFramework.Config` → 配置与数据包（`TableModel`、注册与只读表视图）。
- `NexusFramework.Inventory` → 物品定义、实例与容器（拟建：定义访问、归属索引、操作、查询、事件与快照）。

配置部分已定稿为首个实现切片的契约；物品部分仍为拟议设计。已交付的前置能力见 [D010 Core](D010-core-runtime.md)、[D011 GAS](D011-gas-runtime.md)、[D012 GAS/Luban](D012-luban-integration.md)，不是这里的 Config 或物品实现。边界以 [R006](../requirements/R006-data-pack-config.md)、[R007](../requirements/R007-item-storage.md) 为准；本地化与编排不在本设计范围。评审沿革见 [DR001](reviews/DR001-data-pack-and-item-contracts.md) 与 [DR002](reviews/DR002-config-readiness-review.md)。

## 配置与数据包

### 状态归属与依赖

独立 `NexusFramework.Config` 程序集依赖 Core `NexusFramework` 与 `Luban.Runtime`，不引用 GAS、ECS、Demo 或具体生成类。架构级来源登记、表索引和诊断状态由 `TableModel : AbstractModel` 持有，不为行建 Carrier。宿主在 `RegisterComponents` 显式注册 Model，初始化后在同一宿主线程依序注册数据包，消费方在合并完成后读取。首期不承诺并发注册或读取；注册期间禁止重入注册。编排若存在，只决定来源和顺序；不绕过 Model，也不决定行类型。`packId` 与程序集名不绑定。

### 数据包接口与合并

| 契约 | 职责与关键语义 |
|---|---|
| `DataPackId` / `DataPackConventions` | 集中校验 [R006 的标识约定](../requirements/R006-data-pack-config.md#行键与表约定)。行键和表名精确匹配，查找使用 `StringComparer.Ordinal`；不转小写或修剪输入。 |
| `IDataPackEntry` / `DataPackTableDeclaration` | 包声明提供 `PackId`、`Priority`、`Tables`；表声明只用一个表名（即数据名），可携带行绑定。生成引导构造声明并调用公开注册，不拥有表状态。纯数据声明不提供行绑定。 |
| `TableModel.RegisterDataPack` | 唯一公开写入口，接收包声明和可选的显式数据源。表级提交是内部步骤；不提供可绕开来源登记的 `RegisterTable`，不为单一实现另立 Registry 接口。 |
| `DataPackRegisterResult` / `DataPackTableResult` | 包级区分拒绝与受理；受理不代表所有表成功。逐表区分新建、合并、失败；诊断按原因携带来源标识、表、行键或行号、列、优先级等适用字段。正常失败用结果返回。 |
| `IDataPackDataSource` | `JSONNode Load(DataPackId packId, string dataName)` 同步读取单个表，显式源优先，未指定才用 Model 构造时提供的默认源。不要求 IOC 单例。CLR `null` 表示缺表；JSON `null` 或其他非数组是格式错误，`[]` 是有效空表。 |

**包级预检与登记。** 先检查声明、来源 ID、非空的表声明列表、有效数据源和优先级。空包、无有效源、重复来源、优先级低于最后一次受理的包等均在加载前拒绝，不改变来源、优先级或表。检查通过即登记来源和优先级；即使随后所有表失败，也不释放该 ID，不让优先级倒退，同 ID 不可原地重试。需要重试时由宿主修正来源并重新组装架构；同优先级按调用顺序处理。例：优先级 `20` 的包若通过预检但全表失败，同 ID 重试与随后优先级 `15` 的包均拒绝；若 `20` 的包在预检被拒绝，则不产生这两个限制。重复表声明视为该表失败，不尝试其中任一声明，不影响同包其他表。

**表级校验与提交。** 按表加载并在局部缓冲验证完整数据：表契约、逐行结构、包内该表的重复键、命名空间和键归属均通过后才提交。自有命名空间可新增；其他已登记命名空间只可覆盖该表中已存在的键，含废除行，不得代为新增。废除行是同键完整行，不另开写路径；更高顺位的有效同键行可恢复。已登记来源但目标键不存在，与未知来源分别诊断。覆盖总是用既定存储类型重新解码整行；提交不改旧行对象，不将校验中的半状态暴露给读者。表失败不改变该表，且不回滚同包其他成功表；不存在的表只有首次成功提交才对外可见。

### 行绑定与结构校验

可编译来源从 Luban schema 生成表声明与显式行绑定。绑定含精确 `TRow`、导出 JSON 列契约（列名、类型、可空性，含 `ID` 和 `is_void` 约束）及 `Func<JSONNode, TRow>` 解码方法组，直接绑定生成的 `Deserialize*`。不从 CLR 字段名猜 JSON 列，不用运行时程序集扫描、反射调用或 `cfg.Tables`。`ID` 和 `is_void` 由已验证的 JSON 读出；常规覆盖不改生成行上的 readonly 字段。选择依据及 `ID` / `IsVoid` 形状见 [T010](../tests/T010-config-m1-readiness.md#生成行绑定)。

首个成功新建表的绑定决定存储类型和列契约。可编译来源再声明同名表时，先比较列契约，实际行仍由已登记的解码器读取；纯数据只继承已登记契约，不能新建表。逐行按精确列名拒绝多列、必填列缺失或类型不符。Luban JSON 会省略未赋值的可空列，契约标为可空时才允许省略或显式 `null`，两者均表示空值，不沿用被覆盖行的值；不作字符串到数值或布尔值的转换。未支持的结构报告不兼容，不放宽为任意 JSON。`[]` 没有实际行可校验，纯数据空数组不能证明源 schema 一致；交付工具仍按 [R006](../requirements/R006-data-pack-config.md#加载与工具) 在构建期比较来源 schema 与键的差异。首切片先支持两类夹具用到的非空 `string`、`bool`、`int`；可空字段的输出形状已验证，运行时支持和其他列形状留到后续，不标为已支持。`variant` 只选择编译期结构，不参与覆盖；即使不生成 Luban 索引，Config 的键语义不变。

### 查询与数据源边界

- `TableModel.GetTable<TRow>` / `TryGetTable<TRow>` 按表名与确切存储类型返回缓存的 `ITableReader<TRow>`；缺表或类型不符返回 `null` / `false` 并诊断。视图不暴露表容器；`Get` / `TryGet` / `Contains` 忽略废除行，`IsVoid` 区分废除与不存在，`Count` 统计有效行，`TotalCount` 包含废除行。`CopyRowsTo(List<TRow> destination)` 清空并填充调用方缓冲，仅复制有效行，不保证顺序；复用旧缓冲仍读取上次填充的行，下次查询或复制才反映随后成功提交。
- 行是借用的共享对象：接口不提供写操作，返回的生成行及其集合不得被消费方修改。只读承诺不是深度不可变，不对每次查询复制行；确需长期持有或修改的消费方先映射为自己持有的领域定义。不得调用生成的 `ResolveRef()` 修改借用行。
- 合并后通过 `TryResolveReference<TRow>` 读取目标表及完整行键；入口同时接收来源表、来源行键、引用列。目标缺失或废除时返回 `false` 与默认行，并按完整来源与目标上下文在当前 Model 生命周期内至少报告一次，诊断区分缺表、废除、无此键与存储类型不符。由消费方决定降级；不读生成 `_Ref` 字段。
- 源负责 I/O，不持有合并状态。显式源找不到表不会回落到默认源。Memory、Resources 与 File 已实现；[可选 Addressables 适配器](../implementations/I014-config-addressables-source.md)由宿主指定 Catalog 和寻址规则，异步预取后交给同步注册。适配器在复制文本后释放自己获取的资产句柄，未就绪不阻塞；缺地址与已找到但加载失败分别诊断。Config 核心不依赖 Addressables，也不持有句柄。Resources 路径只是该源的约定，不定义通用打包协议，不复用 GAS loader 的 `[]` 缺表语义。

### 数据包开工门槛

- 版本钉定见 [I007](../implementations/I007-luban-runtime-pin.md)；真实生成行在 Unity Editor 内的验证与 UPM 解析结果见 [T010](../tests/T010-config-m1-readiness.md)。是否进入 M2 以 [P001](../plans/P001-data-pack-delivery.md#依赖与阻塞) 为准。Editor 绑定通过不是 Mono/IL2CPP Player 或裁剪验收。
- 固定架构 ID `1` 只在实际接入对应 Demo 时检查；不影响独立宿主开工。独立切片不改 GAS/ECS 入口或其现有加载器。

## 物品与存储

### 三层模型与定义接入

| 层 | 拟议形状 | 归属 |
|---|---|---|
| 定义 | `IItemDefinitionProvider.TryGetDefinition(string, out ItemDefinitionView)`、只读定义视图中的 `Key` 与 `UseEffectKey` | Config 提供只读行；物品解释字段与规则。`Raw` 若保留，仅是业务读取分类专属字段的 escape hatch，不是框架依赖或稳定 SDK 结构。 |
| 实例 | Core 提供架构内 `int` 载体句柄；一个必需的 `ItemCoreTrait`（`DefinitionKey`、`Count`、`Bound`，高频耐久优先并入）；可选词条列表等 Trait，词条用 `AffixKey` | 每实例状态归 Carrier/Trait，栈内逐件不独立；不建第二套实体或重复存状态的 Model。 |
| 容器 | 同样由 Core 的架构内 `int` 句柄标识；`ContainerTrait` 存类型、容量/槽数、约束标识；`IContainerConstraint` 由注册表按标识提供规则 | 由服务区分句柄代表的载体类型；是否在物品 API 层另加类型包装，留待接口评审。 |

`ConfigItemDefinitionProvider<TRow>(ITableReader<TRow> table, Func<TRow, ItemDefinitionView> map, Func<TRow, string> getKey)` 由业务注入实际表视图，不从字符串表名猜取。表缺失时提供空 provider 并诊断，不抛异常；废除行不出现在定义视图。按旧需求暂按 `NexusFramework.Inventory` 同程序集包含适配器，**程序集硬引用 Config**，可替换 provider 不代表可选 asmdef 引用。早期可用内存 provider 验证逻辑，不代表能移除编译期 Config 契约引用；是否拆出适配器程序集未在本轮决定。装备/使用事件桥接 [GAS](D011-gas-runtime.md)；已有 GAS 效果数字 ID 只可在业务侧适配，最终效果键映射、可选 `ITagMatcher` 与契约包/自定义 Trait 暴露范围仍待确认。

### 归属索引与变更边界

| 索引（由 `InventoryConventions` 集中声明） | 拟议实现 | 基数与生命周期 |
|---|---|---|
| `item.container` | `CarrierGroupIndex<int>` | 容器句柄 → 物品集合，可反查，服务确保一个物品最多一组。双射 `CarrierIndex<int>` 不适用。 |
| `item.slot` | `CarrierIndex<ItemLocation>` | **只登记槽位型**，由 `(ContainerId, SlotIndex)` 作为等值/哈希键；无序容器的 `-1` 是查询结果哨兵，不是索引值。双射值冲突会驱逐，服务必须先探测。 |
| `item.definition` | `CarrierGroupIndex<string>` | 定义键 → 物品集合，创建/销毁/改定义键时维护，不扫描全库。 |

`IItemService` 暴露 `Add`、`Remove`、`Move`、`Swap`、`Split`、`Merge`、`Destroy`、`Use`；`IContainerService.Destroy` 和 `DestroyWithItems` 都返回 `ItemOperationResult`，非空的普通销毁返回 `ContainerNotEmpty`。所有入口（含交换两侧）先完成定义、数量、槽位、容量与策略校验，再成批写入：先解旧归属/槽位再绑定目标，失败不发布半状态，成功后再发事件。服务销毁容器前枚举并解绑槽位，随后销毁物品（若显式要求）再销毁容器；Core 通知注册的索引清理载体记录；索引对以 `int` 直接保存的引用有清理路径，但不会遍历 `ItemLocation` 内嵌的容器值。对外服务通过其接口键注册（如 `RegisterService<IItemService>(…)`），不是靠具体类型推断。

`IItemQuery.GetLocation` 从归属索引取容器并单独取槽位，无槽时返回 `-1`；`CopyItemsTo`、按定义复制和便捷枚举分别服务热、冷路径。`CountHeld(string)` 指全库数量，不带所有权；按所有者的统计由调用方提供容器集。实例过滤没有 `IncludeVoid`（废除属于定义）。使用/装备/卸下仅发事件，由业务/GAS 消费；其他事件与批量策略按 [R007 操作与事件](../requirements/R007-item-storage.md#操作查询与事件)验收。零值移除/销毁返回的句柄可能失效。

### 版本化容器快照

`ContainerSnapshot` 记 `SchemaVersion`、容器类型、容量/槽数、规则，以及 `ItemRecord[]`；槽位用记录下标映射，`-1` 表示空。`ItemRecord` 写完整定义键、数量、耐久、绑定和词条等可选字段，不依赖原始载体句柄或运行时表编号。`IItemSnapshotSerializer` 的序列化/反序列化及 `Restore` 要有可定位的失败结果；恢复前核对容器、定义、记录索引与约束，不能将失败或部分恢复报告为成功。存档子系统调用并落盘或迁移，禁止改回 `CarrierManager.SaveToFile` 的逐载体方式。

### 历史基线与开工门槛

- [工厂场景基线][factory] 的数字键夹具：100 万实例按定义全扫约 221.7 ms、分组索引约 28.3 µs；逐物品 JSON 约 137 B/件、10.2 s，容器批量约 35 B/件、0.95 s，二进制约 12 B/件、0.27 s。按容器做批量快照同时符合归属语义并降低 I/O；二进制只作对照。A1 增加类型信息后，旧逐载体体积不能直接外推。
- [历史性能分析][perf] 曾比较全量 Carrier 与紧凑后端，最终选择全量、不做冷热分离。数字键旧基线近似：10 万 ≈ 85 MB / 2 s 冷构建，50 万 ≈ 425 MB / 10 s，100 万 ≈ 850 MB / 19 s。旧取舍允许 30–300 s 读档，以内存为硬边界；50 万仅是目标，不是新物品模块已测容量。同一旧基线将 PC ≤20 万实例、UI 每容器 ≤500、每帧约 5,000 次搬运或 2,000 次生成/销毁作为参考工作区间；不是本模块可保证的并发或帧预算。字符串键与恢复后读档必须按 [AC-R007-05](../requirements/R007-item-storage.md#ac-r007-05-查询与规模验证)实测，不据历史数据先建 `IItemStorage`。
- 写接口前一起复核「无序容器不入槽索引、容器销毁前解绑、销毁可拒绝」、定义读取实参、完整字符串键和快照失败语义，覆盖失败交换和无悬垂索引。具体 asmdef 位置、词条拆分、槽约束配置、事件批次、定义缓存与失效未定。
- 现有分组 API 会复制结果；热路径零分配要等 Core `CopyMembersTo` 等能力或明确降级，不承诺已有。A1 [历史修复记录][a1]已有 AQN、类型注册表与兜底代码，仍需 Unity 对应版本的 Trait 往返与必要的 Player 裁剪确认，才能验收物品快照；不是 Config 或物品非存档切片的开工前置。以独立测试记录实际结果。

[d006]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/design/D006-data-pack-interface-design.md
[d007]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/design/D007-item-storage-interface-design.md
[perf]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-17-perf-impact-on-config-item-design.md
[factory]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-17-factory-scenario-baseline.md
[a1]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-17-a1-trait-deserialization-fix.md
