# I009 Config Resources 数据源与 Luban 夹具实现

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| Resources 适配与独立宿主接入 | 已完成 | 未发布工作区：新增 Resources 数据源，复用 `TableModel` 注册与读取。 |
| Excel 输入及可再生成夹具 | 已完成 | 未发布工作区：本体和纯数据覆盖工作簿均可通过独立 `luban.conf` 导出。 |

## 范围

- `NexusFramework.Config` → 配置与数据包 → `ResourcesDataPackSource`、`TableModel` 独立集成夹具。

## 实际改动与遗留

本切片新增 15 个夹具、工具和测试文件，改动 3 个现有文件，不计 Unity 自动生成的 `.meta` 和治理文档。按 [P001 M2](../plans/P001-data-pack-delivery.md#里程碑) 与 [D014 数据源边界](../designs/D014-data-pack-and-item-storage.md#查询与数据源边界) 落地。`NexusFramework.Config` 启用 UnityEngine 引用供适配器使用，程序集的直接依赖仍为 Core 和 `Luban.Runtime`；未修改 `TableModel` 或 Memory 源的合并规则，不牵连 GAS、ECS、Demo。既有测试宿主改为接收 `IDataPackDataSource`，供两类来源复用。

`ResourcesDataPackSource.Load` 校验包标识和数据名，在 Unity 主线程按 `DataPacks/{packId}/{dataName}` 读取 `TextAsset`。只有目标文本资源未找到才返回 CLR `null`；其他合法 JSON 节点由 `TableModel` 判断结构。空文本、明显截断的根容器和 SimpleJSON 解析异常按现有加载失败路径返回诊断，不进入合并；不承诺通用严格 JSON 校验。该源不缓存或主动卸载共享 `TextAsset`，不保存注册结果，也不干预数据源默认选择。

本体与覆盖工作簿使用独立工程配置，共用 `Tables.xml` 注册单键 `Tbconfigresourcesprobe`；Luban 从工作簿 `##var`、`##type` 表头读取行结构。再生脚本在临时目录运行仓库内置 CLI，只更新列出的输出：本体生成行代码及 JSON，覆盖只导出 JSON。原生生成的 `Tables` 与表包装随测试程序集编译，但测试只绑定 `ItemRow.DeserializeItemRow`，不构造 `Tables`。两个生成的 JSON 和三份手写边界输入都放在编辑器测试的 Resources 中。该脚本不是面向业务的正式生成引导，不改现有 GAS Luban 工程，也未引入 Python 第三方运行依赖。

## NF 组件代码索引

### Resources 数据源

- [DataPackDataSources.cs](../../Assets/NexusFramework.Config/DataPackDataSources.cs) · `ResourcesDataPackSource.Load`：路径校验、TextAsset 读取与 Luban JSON 解析；沿用 `IDataPackDataSource`。
- [NexusFramework.Config.asmdef](../../Assets/NexusFramework.Config/NexusFramework.Config.asmdef) · `noEngineReferences`：允许适配器使用 Unity Resources API，不新增业务程序集引用。

### Excel 输入与生成

- [本体工作簿](../../Tools/ConfigResourcesFixture/Data/items.xlsx)、[覆盖工作簿](../../Tools/ConfigResourcesFixture/Overlay/items.xlsx) · `Items`：`ID:string`、`is_void:bool`、`stack_limit:int` 的表头与输入值。
- [本体 luban.conf](../../Tools/ConfigResourcesFixture/luban.conf)、[覆盖 luban.conf](../../Tools/ConfigResourcesFixture/Overlay/luban.conf)、[Tables.xml](../../Tools/ConfigResourcesFixture/Tables.xml) · `Tbconfigresourcesprobe`：共享显式表定义，从两个独立来源各读一个工作簿。
- [generate.py](../../Tools/ConfigResourcesFixture/generate.py) · `sync_fixture`：生成/核对 `ItemRow.cs`、`Tables.cs`、`Tbconfigresourcesprobe.cs` 及两个资源 JSON。不写 Unity `.meta`；`--check` 不更新资产。

### 独立集成夹具

- [ResourcesDataPackSourceTests.cs](../../Assets/Tests/ConfigDataPacks/ResourcesDataPackSourceTests.cs) · `ResourcesDataPackSourceTests`：真实生成行的本体与覆盖、换源一致性及坏表隔离。
- [TableModelTests.cs](../../Assets/Tests/ConfigDataPacks/TableModelTests.cs) · `ConfigTestArchitecture`：用同一 Core 生命周期挂载两类数据源。
