# NexusFramework Config

**0.2.0-pre.1** · [Git 安装依赖](https://github.com/FengLiuli/NexusFramework/blob/config-v0.2.0-pre.1/Release/upm/config.json) · [Atlas 用法知识](Documentation~/index.md)

从 Luban 导出的 JSON 读取类型化配置，并按来源优先级合并。适用于物品、战斗规则、关卡参数等静态定义；不持有玩家存档或运行中实体状态。

## 版本与依赖

本版为 `config-v0.2.0-pre.1`，提供严格输入校验和预设映射。

本工作区依赖 NexusFramework Core `3.0.0-pre.1` 和 Luban Unity Runtime `1.2.0`（仓库固定提交 `061314200e2f03307c4d90b448e1de7b85431905`）。最低 Unity 版本声明为 `2022.3`，不代表所有平台已通过验证。

独立读表不需要 ECS、GAS、Content 或 Addressables。消费方 asmdef 显式引用 `NexusFramework.Config` 和其代码直接使用的 `NexusFramework`、`Luban.Runtime`。使用 Addressables 来源时，宿主另装 `com.unity.addressables`（`[1.22.3,2.0.0)`），并引用随包提供的 `NexusFramework.Config.Addressables`。不使用该来源时无需安装。GAS 和 Content 的可选 Config 适配由各自的包提供。

Unity Git 包不能仅凭传递依赖的版本号找到 Git URL；宿主应为 Core、Luban 与 Config 明确指定来源，并核对 `Packages/packages-lock.json` 中的来源和提交。候选版不使用虚构的 Git 标签。生成工具在仓库的 `Tools/ConfigDataPacks`、`Tools/Luban` 和 `Tools/Luban.Agent`，不随运行时包分发。

## 从 config-v0.1.0-pre.1 升级

对比该标签，诊断对象新增两个公开只读属性 `RequestedRowType` 与 `ActualRowType`。读取失败时请检查每张表的诊断。本版还提供预设映射。

升级前用实际源文件复验解码后重名的 JSON 字段、数值是否能精确表示为 Int32、错误编码和行键。
例如 `24.0` 可表示整数，额外小数位不能因浮点舍入变成合法整数。修正原表并重新导出，
需要改名的稳定键另行迁移存档。关闭后旧读视图会清空，重启时重新取表。

运行 `python -I Tools/verify-config-candidate.py` 时选择 `base`、`addressables`、
`validate` 或 `worktree`，传入 `--commit` 与 `--unity`。前两项用本机 Git 仓库和已缓存的
Luban 运行时，适配测试在 PlayMode 中读取真实目录。后两项分别检查固定提交和工作树中的包，
结果应分开记录。

## 启动与生命周期

宿主先初始化含 `TableModel` 的架构，再按优先级升序登记包；同级按登记顺序。`Accepted` 表示包的标识和优先级已保留，不等于所有表成功。表验证通过后逐表提交：失败表不会修改已有结果，同包后续表仍可结算。宿主检查必需表与合并后的业务引用，再发布可用会话。纯数据覆盖替换完整行，不新建表；外来源键须命中同表既有键，废除记录保留键供后续恢复。

读表按精确类型与完整字符串键（例如 `core:item.tonic`）；`WrongRowType` 可取 `RequestedRowType` / `ActualRowType`。读视图借用行值，不是可编辑快照；架构关闭后旧视图为空，重建不会复活旧视图。Model 不释放宿主提供的默认源；Memory 节点、Addressables 源与 Catalog 由调用方管理。只实现 `IArchitecture` 的宿主须自行延后关闭，等整包登记退出再清理。

## 从合表结果建立预设

工作树中的新建项目模板启用 `generatePresets`。已有 `config-pack.json` 可加入
`"generatePresets": true`，未声明时保留原输出集合。生成器按实际 Luban 行类的公开只读字段
生成可序列化的 Trait 和 `ConfigPresetRegistration.Map`，支持本工具已接受的 string、bool 和 int 列。
生成类型可与项目自定义映射共存。

先检查每个来源和每张表的登记结果。全部合并完成后，用新的构建器建立一个目录版本。

```csharp
var builder = new PresetBuilder();
configdemo.ConfigPresetRegistration.Map(tables, builder);
builder.Map("tbconfigdemoprobe", tables.GetTable<configdemo.DemoItemRow>("tbconfigdemoprobe"),
    row => row.ID, row => new Stats { Maximum = row.StackLimit * 4 + 4 });
using var catalog = builder.Build(carriers, MissingPresetPolicy.RejectCatalog);
var key = new PresetKey("tbconfigdemoprobe", "core:item.tonic");
var stats = catalog.Read<Stats>(key);
```

示例中的 `Stats` 是项目定义的 `DataTrait`。换算公式仅用于检验同一行可以映射成不同数据。
可用 `Set` 为指定预设增加或替换一种 Trait。项目与 Mod 先按同一规则登记本地数据和结构，
再按项目选定的顺序应用这些映射。需要依赖时用 `Require` 说明目标，组合时选择拒绝整个目录
或用 `OmitDependent` 略去依赖缺失的条目及其间接使用者。查询阶段不再补建缺失定义。

`TableModel` 的表视图会随合并更新，已建立的目录保持原始数据。目录内的预设 Carrier 由目录独占，
使用方按只读约定访问。跨版本保存表名和完整行键，重新调用 `TryGet`，不要沿用旧编号。
`TryCreate` 接收项目自己的初始化函数，可从同一最大生命生成独立的生命上限和当前生命。
实例归调用方管理。在宿主关闭前释放目录，已生成的实例仍可使用。

仅装 Core、Config 和 Luban 的测试入口为仓库中的
`python Tools/verify-config-upm.py <工程外的新目录> --presets-only --unity <Unity.exe>`。
完整的实例映射、标签查询和跨版本用例见 `Tools/ConfigDataPacks/PresetCatalogTests.cs`。

## 从已发布的 0.1.0-pre.1 试用 P006 源码

- 生成前检查实际正式数据：运行 `generate --check`，再在目标组合最小启动。生成预检会拒绝不合规行键、重复行键、未登记命名空间及没有同表目标的外来源覆盖。修正工作簿和来源顺序后重新导出，不修改生成文件来绕过检查。
- File 严格解码 UTF-8 和带 BOM 的 UTF-16/32；非法字节、同名 JSON 成员、拼接根均报 `LoadFailed`。Resources / Addressables 在 `TextAsset.text` 边界执行字符层校验，无法追溯资源导入前字节。Memory / 外部源提供的已有节点也无法恢复原文字面量。
- `Int32` 列只接受数学上精确且在范围内的整数；依靠浮点舍入或下溢才变成整数的输入报 `InvalidColumnValue`。字符串中的 U+FEFF 不再被当作 BOM 丢弃。
- 若已持久化或对外发布的键确需改名，先由消费方迁移引用与存档；Config 不会自动改写键。验证本地 Catalog 和实际目标 Player，不能用本地 `file:` 或 Editor 结果替代 Git 安装或平台验收。

<!-- BEGIN TRANSITIONAL APIS（由扫描器生成，勿手改） -->

## Transitional APIs

| API | Replacement | Removal | Migration |
|---|---|---|---|

<!-- END TRANSITIONAL APIS -->
