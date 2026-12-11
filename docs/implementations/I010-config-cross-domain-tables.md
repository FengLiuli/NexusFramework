# I010 Config 物品与战斗效果跨领域接入

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 按 schema 生成包声明与注册入口 | 已完成 | 未发布工作区：现有夹具脚本已从 Luban Agent 读取列契约，并生成静态行绑定。 |
| 两个领域消费同一合并视图 | 已完成 | 未发布工作区：新增两份效果 Excel 和两个只读领域定义；验证结果另记 [T013](../tests/T013-config-cross-domain-tables.md)。 |

## 范围

- `NexusFramework.Config` → 配置与数据包 → Luban 行绑定生成、跨领域集成夹具。

## 实际改动与遗留

本切片新增 8 个工作簿、生成物和测试文件，改动 3 个原文件，不计 Unity `.meta` 和治理文档。修改项是夹具生成脚本、共享表定义和生成的 `Tables.cs`。新增项包括两份效果工作簿、两份效果行 JSON、本体的效果行与表包装、生成的包注册入口及一个集成测试文件。

先在既有物品工作簿上把 [I009](I009-config-resources-tables.md) 的固定产物清单改为按 Luban schema 发现表、行类型和列。脚本使用现有 `Luban.Agent schema` 读取本体与覆盖工程的导出结构，检查表集合与列契约后分别生成到临时目录。它将 `ID`、`is_void` 和业务列绑定到本体类型的 `Deserialize*` 方法组，生成一个可转调 `TableModel.RegisterDataPack` 的静态入口。工具不加载 Unity 程序集，不读取 CLR 字段确定列名；覆盖包只生成 JSON，仍由调用宿主构造纯数据声明。只有预期输出齐全才更新落盘的生成文件。

通用入口能生成单表声明后，再加入效果工作簿、共享 XML 的表声明和消费夹具。两个独立消费方经 `TableModel.GetTable<TRow>` 读取同一套合并视图，将各自业务字段投影为 `readonly struct`。它们不持有或修改生成行，也不引用生产 GAS、ECS、Inventory 或 Demo。`Assets/NexusFramework.Config` 和 M2 的 Resources 回归在本切片不改。

代码审查后，生成入口的框架类型改用全限定名，避免业务行同名遮蔽。换源用例使用记录实际加载请求的 Memory 包装，确认比较的两包两表确实来自不同来源，而不是两个宿主误用同一个 Resources 源。

生成工具仍是面向本夹具的入口，目前限无表/行子命名空间的 `string` 主键与 `string`、`bool`、`int` 列。两包的列兼容检查用于生成前拒绝，不提供面向用户的完整 schema/键差异报告。通用模板、Demo、File、Addressables 和 Player 留在 [P001](../plans/P001-data-pack-delivery.md) 后续；无运行战斗或生产模块迁移。

## NF 组件代码索引

- [generate.py](../../Tools/ConfigResourcesFixture/generate.py) · `table_specs`、`emit_registration`、`sync_fixture`：由导出 schema 产出可编译来源声明与注册入口，同时隔离本体和覆盖导出。
- [Tables.xml](../../Tools/ConfigResourcesFixture/Tables.xml) · `Tbconfigeffectdefinitions`：[本体效果表](../../Tools/ConfigResourcesFixture/Data/effects.xlsx)与[覆盖效果表](../../Tools/ConfigResourcesFixture/Overlay/effects.xlsx)共用的显式定义，列来自各自工作簿。
- [ConfigPackRegistration.cs](../../Assets/Tests/ConfigDataPacks/Editor/Generated/ConfigPackRegistration.cs) · `Register`：生成的静态包入口，两类绑定走同一运行时入口，不构造生成的 `Tables`。
- [CrossDomainConfigTests.cs](../../Assets/Tests/ConfigDataPacks/CrossDomainConfigTests.cs) · `ItemDefinitions.Read`、`EffectDefinitions.Read`：两类只读业务投影；同文件验证本体、覆盖、追加与换源。
