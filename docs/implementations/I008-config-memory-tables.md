# I008 独立 Config 与 Memory 表切片实现

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [独立表运行时与内存来源](#实际改动与遗留) | 已完成 | 未发布工作区：独立程序集、逐包入口、行绑定、表存储、读表与 Memory 来源已落地。 |
| [独立宿主用例](#独立配置测试) | 已完成 | 未发布工作区：用例通过独立 Core 宿主访问 Config；执行结果另记测试文档。 |

## 范围

- `NexusFramework.Config` → 配置与数据包 → `TableModel`、`DataPackRowBinding`、`MemoryDataPackSource`。

## 实际改动与遗留

本切片新增 7 个代码、asmdef 及用例文件，未修改或删除既有源码；Unity `.meta`、项目包钉定与治理文档不计入这个口径。依据 [D014](../designs/D014-data-pack-and-item-storage.md#配置与数据包) 实现 [P001 M2](../plans/P001-data-pack-delivery.md#里程碑) 的第一个切片。运行时直接依赖 Core 与 `Luban.Runtime`，无 GAS、ECS、Demo 或编排依赖。

宿主把 `TableModel` 挂到架构。`RegisterDataPack` 先验证包声明、来源和顺序再登记接受；随后逐表调用数据源获取数组。每张表用首个成功声明的绑定校验导出列并解码，在整张表通过后才提交。受理的来源不会因全表失败而撤销；发生表级失败时不触碰该表原数据，也不回滚其他成功表。读表返回同一份缓存视图，废除记录只参与总数、诊断与恢复；替换时不会修改已借出的旧行。引用在读取时访问合并后的表，聚合的查询诊断可复制到调用方缓冲，包和表的注册诊断由本次结果返回。

初轮实现后补齐了审查发现的边界：注册复用 Core `IArchitectureLifecycleCoordinator.ProtectExecution` 防止来源或解码回调同步结束宿主；逐包预检在读取其他字段前拒绝非法 ID，读取表数组或行节点失败按表返回，也拒绝值为 CLR `null` 的 `JSONString`。普通表查询诊断按原因、表名和行类型去重，停用后不再写入查询诊断。

使用显式绑定，不反射查行类型或调用生成的 `ResolveRef()`。首期只接受非空 `string`、`bool`、`int` 列，不承诺深度不可变、并发访问或热更。Memory 源保留输入节点，注册期间不允许调用方修改，注册成功后存储解码行而非合并用 JSON 缓存。Resources/真实生成产物、File、Addressables、模板与差异工具不在本切片；未迁移现有业务链路。

## NF 组件代码索引

### 表注册、行绑定与查询

- [NexusFramework.Config.asmdef](../../Assets/NexusFramework.Config/NexusFramework.Config.asmdef) · `NexusFramework.Config`：独立运行时程序集及直接依赖。
- [DataPackContracts.cs](../../Assets/NexusFramework.Config/DataPackContracts.cs) · `DataPackId`、`DataPackEntry`、`DataPackRegisterResult`：标识规范、包/表声明和定位诊断。
- [DataPackRowBinding.cs](../../Assets/NexusFramework.Config/DataPackRowBinding.cs) · `DataPackRowBinding.Create`、`ValidateRow`：复制列契约，绑定强类型解码，拦截缺列、多列、错类型和越界数值。
- [TableModel.cs](../../Assets/NexusFramework.Config/TableModel.cs) · `RegisterDataPack`、`TableStorage<TRow>.Merge`、`TryResolveReference`：同架构内的包级预检、逐表暂存与提交、查询与引用定位。

### 数据源

- [DataPackDataSources.cs](../../Assets/NexusFramework.Config/DataPackDataSources.cs) · `IDataPackDataSource.Load`、`MemoryDataPackSource.SetTable`：同步的表级输入和 CLR `null` 缺表语义。

### 独立配置测试

- [NexusFramework.Config.Tests.asmdef](../../Assets/Tests/ConfigDataPacks/NexusFramework.Config.Tests.asmdef) · `NexusFramework.Config.Tests`：独立 EditMode 测试程序集，不使用 GAS、ECS、Demo 或既有外层测试程序集。
- [TableModelTests.cs](../../Assets/Tests/ConfigDataPacks/TableModelTests.cs) · `ConfigTestArchitecture`、`TableModelTests`：独立宿主和强类型行夹具，从 `GetModel<TableModel>()` 核对注册、合并、隔离、读表与引用。
