# IS002 GAS 官方表格接入首切

在基线 `a2cbd4e` 上交付 ASC 和属性集。GAS 核心、旧 Loader、ECS 战斗装配不变。

## 创建与生成

Unity 菜单 **Tools → NexusFramework → GAS → Config Tables**：用 **Create Empty Tables** 在选定目录创建含表头的六个 Excel、schema 和清单。已有文件按字节保留，创建不需要 Python。**Validate Source Tables** 在临时目录执行 Config 生成器，不写正式产物；**Generate** 输出到指定目录；**Check Generated Files** 比对现有产物。后三项要求本工作区的 `Tools/ConfigDataPacks`、`Tools/Luban`、`Tools/Luban.Agent`、PATH 上的 Python 3.10+ 和 .NET 8。源码校验检查 Luban schema 和包，跨表引用则在注册合并后由官方映射校验。

首次从第 4 行输入数据，A 列留空。例子仅在文档，不预填进工作簿：

| 工作簿 | ID | is_void | 其余列 |
|---|---|---|---|
| `attribute_sets.xlsx` | `core:gas.set.vitals` | false | `set_code=21` |
| `attributes.xlsx` | `core:gas.attr.hp` | false | `attribute_set_id=core:gas.set.vitals`，`attribute_code=31`，`initial_value=125.5`（以文本输入） |
| `ascs.xlsx` | `core:gas.asc.scout` | false | `level=3`，`attribute_set_id=core:gas.set.vitals` |

每个 ASC 关联一个集，一个集可以有多个明细行。覆盖填写完整同行；属性初值按不变量格式解析为有限 `float`。表键用命名空间字符串，数值代码只用于当前 GAS 属性地址。发布前将示例覆盖来源 `com.example.gas` 换成自己的包 ID。覆盖不会改已生成运行时角色；角色按最终包快照启动。

## 启动入口

本切片的 `NexusFramework.GAS.Config` 为源码侧可选程序集，GAS 和 GAS Editor 都不依赖它。项目把生成注册与生成行放在消费侧同一 asmdef，显式引用 `NexusFramework`、`NexusFramework.Config`、`NexusFramework.GAS`、`NexusFramework.GAS.Config` 及 `Luban.Runtime`；若消费程序集直接使用生产 Carrier/GAS 宿主类型，也引用 `NexusFramework.ECS`。默认输出为 `Resources/DataPacks`，可用 `ResourcesDataPackSource`；改用文件源时传实际 `DataPacks` 根目录。

1. 初始化登记了 `TableModel` 的 Config 宿主，再调用 `gasconfig.ConfigPackRegistration.RegisterAll(tables)`；检查所有必需包和表均成功。
2. 用下面的字段投影读取合并结果。官方映射负责属性组合、代码与初值校验、引用诊断和快照内编号；项目投影不写入任何定义。

```csharp
var snapshot = GasTableConfiguration.Read<gasconfig.AttributeSetRow, gasconfig.AttributeRow, gasconfig.AscRow>(tables,
    row => (row.ID, row.SetCode),
    row => (row.ID, row.AttributeSetId, row.AttributeCode, row.InitialValue),
    row => (row.ID, row.AttributeSetId, row.Level));
```

3. 把快照交给 GAS 宿主构造函数，在 `OnInit`（调用 `base.OnInit()` 后）调用 `snapshot.InstallDuringInitialization(this)`，再由原 `OnInitialized` 安装战斗定义。使用 `snapshot.TryGetAscId(key, out var id)` 解析建角请求；仅持久化字符串键，不持久化快照编号。缺失/废除引用由 `TableModel.TryResolveReference` 记录结构化诊断，快照创建失败，不启动 GAS。启动后调用安装会被拒绝；纯 C# 接入保持原样。

这里不在 GAS 初始化中注册包，也不在 GAS 初始化后补映射。未实现同宿主新装配契约、热重载、Tag、技能、效果、时间轴、Cue 和 MMC。生产路径的消费示例见 [`GasConfigOfficialTests`](../../Assets/Tests/GasConfigOfficial/GasConfigOfficialTests.cs)。
