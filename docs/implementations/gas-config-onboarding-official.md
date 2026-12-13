# IS002 GAS 官方表格接入

首切在基线 `a2cbd4e` 上交付 ASC 和属性集。扩展版保留三表 `Read` 和原始列，另提供 `ReadCombat` 读取 11 表。两条路径均不依赖 Demo、旧 Loader 或生成行的具体程序集。

## 创建与生成

Unity 菜单 **Tools → NexusFramework → GAS → Config Tables**：用 **Create Empty Tables** 在选定目录创建含表头的 22 个 Excel（Data 和 Overlay 各 11 个）、schema 和清单。已有文件按字节保留，创建不需要 Python。**Validate Source Tables** 在临时目录执行 Config 生成器，不写正式产物；**Generate** 输出到指定目录；**Check Generated Files** 比对现有产物。后三项要求本工作区的 `Tools/ConfigDataPacks`、`Tools/Luban`、`Tools/Luban.Agent`、PATH 上的 Python 3.10+ 和 .NET 8。源码校验检查 Luban schema 和包，跨表引用则在注册合并后由官方映射校验。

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

## 战斗表扩展

旧工程继续调用 `Read`，不需要新增表。创建入口仍按模板 schema 的 GUID 解析 Assets/Package 路径，只补缺件，不覆盖已有 `Tables.xml`。升级时需自行合并其中新增的八个 table 声明并重新生成。完整投影见 [`GasConfigOfficialTests.MapCombat`](../../Assets/Tests/GasConfigOfficial/GasConfigOfficialTests.cs)，其 `ReadCombat` 在三表投影后继续读取：

| 工作簿 | 其余列（各表均以 `ID`、`is_void` 开头） |
|---|---|
| `tags.xlsx` | `name`：可规范化且唯一的运行时 Tag，例如 `gas.state.ready` |
| `asc_tags.xlsx` | `asc_id`、`tag_id`：每行一个初始 Tag |
| `grants.xlsx` | `asc_id`、`ability_id`：每行一项授予；同角色不能重复授予同一技能 |
| `abilities.xlsx` | `timeline_id`、可空 `required_tag_id`：时间轴技能及激活要求 |
| `timelines.xlsx` | `duration_frames`、`trigger_frame`、`effect_id`：单段、不循环，触发帧从 0 开始且小于时长，目标为自己 |
| `effects.xlsx` | `attribute_id`、`operation`（`Add` / `Minus`）、`magnitude`、可空 `mmc_id`、可空 `cue_id`：瞬时修改一项属性 |
| `cues.xlsx` | `cue_key`、可空 `required_tag_id`：施加时播放，项目字典显式绑定支持 `XParamNone` 且有公共无参构造函数的 `GameplayCueBase` 类型 |
| `mmcs.xlsx` | `scale`、`offset`：幅值 × scale + offset；这两列及幅值均以有限浮点数文本录入 |

所有 `_id` 字段指向对应表的字符串键。按合并后有效行的键序分配临时编号，用 `TryGetAbilityId` 解析技能键，再通过 `RequestActivateAbility` 请求激活。映射检查关联缺失、废除、重复以及授予对象是否具备目标属性集。Cue 和 MMC 随效果组件构造，不改宿主全局数组；`LinearMagnitude` 使用注入的 `MmcParaFloatScale`，避免内置 `MMCScalableFloat` 仅读私有序列化字段导致覆盖值无效。此路径不是通用技能编辑器，不含多轨、多目标、持续效果或热重载。

正式夹具在 `Tools/GasConfigOfficialFixture`。本体 Mana 64，技能第 2 帧施加 `Minus`，幅值 5，本体和覆盖的 scale 分别为 2、3，offset 均为 1；预期分别剩 53、48，并播放一次 Cue。Broken 包含故意错误的 ASC 和授予引用，仅用于失败测试。隔离目录运行 NF.Config `generate` 和 `--check`，空模板 22 份 JSON 均为空数组，正式夹具回查 58 个自管文件；独立 .NET 宿主实测合并后修饰器幅值 11、16 以及缺失 `ability_id` 的拒绝。该自检不等同于 Unity 生产帧验收。
