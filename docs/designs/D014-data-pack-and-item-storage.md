# D014 配置数据包与物品存储设计

## 内容清单

最后编辑版本：2.0.0

| 内容 | 状态 | 依据 |
|---|---|---|
| [配置与数据包接口](#配置与数据包) | 正在进行 | 汇入 `core-v2.0.0` 的 [D006][d006]、R006 与历史审查修订，拟议接口尚未重新评审。 |
| [物品与存储接口](#物品与存储) | 正在进行 | 汇入 `core-v2.0.0` 的 [D007][d007]、R007 与历史审查修订，拟议接口尚未重新评审。 |
| [全量 Carrier 与批量快照的取舍](#历史基线与开工门槛) | 已完成 | 确认基准：`core-v2.0.0` [D007 §四、§七][d007] 与[性能分析 §五][perf]，是历史决策而非容量验收。 |
| 配置、物品实现与验收 | 未开始 | 两模块无源码入口；接口确认、实现和验收均未由本轮文档整理完成。 |

## 范围

- `NexusFramework.Config` → 配置与数据包（拟建：`TableModel`、注册与只读表视图）。
- `NexusFramework.Inventory` → 物品定义、实例与容器（拟建：定义访问、归属索引、操作、查询、事件与快照）。

本文是**拟议设计**。已交付的前置能力见 [D010 Core](D010-core-runtime.md)、[D011 GAS](D011-gas-runtime.md)、[D012 GAS/Luban](D012-luban-integration.md)，不是这里的 Config、物品、本地化或内容包实现。边界以 [R006](../requirements/R006-data-pack-config.md)、[R007](../requirements/R007-item-storage.md) 为准；本地化与编排不在本设计范围。旧意见及其证据见 [DR001](reviews/DR001-data-pack-and-item-contracts.md)，并非本轮对接口的确认。

## 配置与数据包

### 状态归属与依赖

`NexusFramework.Config` 拟依赖 `NexusFramework` 与 `Luban.Runtime`。架构级合并状态、已注册来源及表由 `TableModel : AbstractModel` 持有，表内用（字符串键 → 行）字典承载，不为每一行建 Carrier。行类型由上层传入，Core/GAS 不依赖 Config，Config 也不引用具体生成类。业务/编排显式注册 `TableModel`（`GetModel` 不自动创建），Demo 只在自身启动追加接入，不改 `GASArchitecture` 基类或现有 Loader。编排可不存在；若存在，只确定来源和顺序，不绕过 Model 合并。

### 数据包接口与合并

| 契约 | 拟议职责与关键语义 |
|---|---|
| `DataPackId` / `DataPackConventions` | 值语义及 `TryParse`；按 [R006 行键与表约定](../requirements/R006-data-pack-config.md#行键与表约定)集中维护命名及 Luban 约定。合法包标识的构造和注册时的归属/重复检查分开。包清单与依赖治理留给编排。 |
| `IDataPackEntry` / `DataPackTableDeclaration` | 前者提供 `PackId`、`Priority` 和 `Tables`；声明提供表名、可选 `Type RowType`、数据名（同表名）。生成入口只声明元数据，生成引导转调注册，不重造加载器。 |
| `IDataPackRegistry` | 拟提供 `RegisterDataPack(IDataPackEntry entry, IDataPackDataSource source = null)` 与 `RegisterTable(DataPackTableRegistration registration)`；后者承载表、可选行类型、来源、优先级与原始 `JSONNode`，作为共用注册原语，不能成为绕过行键及 schema 校验的入口。 |
| `DataPackRegisterResult` / `DataPackTableResult` | 包级重复 `AlreadyRegistered` 与乱序在逐表前拒绝；表级区分新建、合并、缺表、不兼容、`DuplicateKey`、反序列化失败等。失败按层报告且保留定位诊断。 |
| `IDataPackDataSource` | `JSONNode Load(DataPackId packId, string dataName)`，不绑某一个包，不缓存。显式源优先；不要求注册成 IOC 单例。若用 IOC 配置默认源，须按 `RegisterUtility<IDataPackDataSource>(…)` 的接口键注册；若无任何有效源则报告失败。 |
| `TableModel.GetTable<TRow>` / `ITableReader<TRow>` | 按表名和确切的存储行类型获取，`TryGetTable` 失败返回 `false`。只读表接口不变型（含 `TryGet(string, out TRow)`）；键均为 `string`，提供 `TableName`、`Count`、`TotalCount`、`Contains`、`IsVoid`、`Get`、`TryGet`、`All`、`Pairs`。`Get` 在缺失/废除时取默认；不保留与其同义的 `GetOrDefault`。 |
| `ITableView` | 通过合并视图以 `(tableName, string rowKey)` 解析引用；解析入口须能取得引用列上下文以给出诊断。不要调用生成的 `ResolveRef()`，也不虚构具体行类型。 |

处理顺序：调用方先低后高注册（设计以拒绝乱序作为最低保障，批量排序入口另议）；每表根据已有存储类型或新表声明取得约定元数据。`ITableIntrospector`、`ITableSchemaValidator`、`ITableMerger` 是拟议内省、校验、合并分工，不默认属于公开 SDK。反射发现 `ID`、`is_void`、列及 `Deserialize{TypeName}(JSONNode)`，每种类型缓存；校验对象包含传入 JSON 的实际列与类型，不能只比较 `Type`；异常转成字段级诊断。完整验证一张表的待提交行后才发布该表更新，保证失败表不改旧表，包内其他成功表保留。高优先级整行重新反序列化为存储类型，绝不反射改 readonly 字段；同键非废除完整行可反转 tombstone。查询热路径用字典，不重复内省，不暴露可变表容器。

不采用「每来源一份 `cfg.Tables`」或不同程序集生成同名行类型：生成表集合固定，跨 `Tables` 引用可能变成无诊断的 `null`，同名 CLR 行类型也不等同；编译期 `variant` 只能选一种结构，不是运行时 diff。无行类型的来源只覆盖已注册表，和可编译来源共用合并路径。Config 的 `null` 缺表不传给期望 `[]` 的 GAS/Luban loader。Resources 是可选参考实现，内存源用于独立测试，File 与 Addressables 不是最小切片开工条件。

### 数据包开工门槛

- 钉定 `Packages/manifest.json` 的 Luban Unity 依赖 commit，将 CLI、UPM 和生成形状基准写入验证记录。旧审查只看到 lock 的 hash，当前 manifest 仍是裸 URL，不能认为已钉定。Luban CLI 已在工具链中，不再等待下载。反射路径上线前必须确认 IL2CPP 保留与 AOT 行为。
- 用最小表验证 Luban `string ID` 的 `index`、`ref` 与输出形状，扩展验证 `variant` 不改变合并假设；若不支持生成字符串索引，改用不声明 Luban index 加 `TableModel` 自建字典，保持外部字符串键。
- 核对 Demo 的显式架构 ID `1` 与工厂自动分配冲突；旧修订建议保留直接构造，先 `ArchitectureFactory.ReserveId(1)`，不顺带重构架构生命周期。进入 Demo 接入前要确认并验证此处置；旧计划把它与钉版列为开工阻塞，本计划保留确认门，不视作已改。
- 进入实现前确认逐包入口和优先级约束、表级原语的来源/顺序语义与包级失败报告。大表枚举选缓存只读视图或 `CopyRowsTo`，引用诊断签名、表命名前缀、`packId` 与程序集名的映射、Resources 打包以及 Addressables 装载时序待定。推进条件见 [P001](../plans/P001-data-pack-delivery.md)。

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
