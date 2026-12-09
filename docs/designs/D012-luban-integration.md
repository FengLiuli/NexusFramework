# D012 Luban 配置桥接设计

## 内容清单

最后编辑版本：2.0.0

核对基准：GAS `2.0.0`、仓库工具链 [Luban 版本戳](../../Tools/LUBAN_VERSION.txt)。

| 内容 | 状态 | 依据 |
|---|---|---|
| 需求与选定方案 | 已完成 | `43649f9`：Luban CLI、生成器、ConfigModel 和初始化顺序的静态核对。 |
| 关键约束与风险 | 已完成 | `43649f9`：现行生成物、资源设置及工具链版本戳；不等于端到端通过。 |

## 范围

- NF.GAS → 配置与代码生成
- 项目工具链 → Luban

## 需求与选定方案

以 [R003：类型映射](../requirements/R003-luban-config-loader-helper-methods.md)、[R004：运行时 ASC](../requirements/R004-runtime-asc-creation-from-luban.md)、[R005：工具链](../requirements/R005-luban-ai-toolchain.md) 为输入。链路拆成三层，避免让 Core 或 GAS 运行包依赖具体玩法表：

1. **导出**：Luban CLI 根据 `luban.conf` 和表格生成 `cfg.*` C# 与 JSON。`Luban.Agent` 提供校验和 schema 查询，MCP 是可选的调用入口，不参与运行时装载。
2. **桥接**：GAS Editor 生成器输出实现 `IConfigLoader` 并引用 `cfg.Tables` 的 C#。生成文件和表类归宿主或 Demo，不应作为 `com.nexusframework.gas` 的内置数据。改变 schema 后先导出，再重新生成桥接并验证 Unity 编译。
3. **运行**：宿主向 `LoadTables` 提供表名到 JSON 节点的加载函数，再用 `RegisterAllConfigTo` 批量注册，或按需注册到 `ConfigModel`。需要类型映射的转换必须等 Service 初始化后执行；宿主可在重写的 `OnInitialized` 中注册，再调用基类方法烘焙 Tag。单纯生成文件、构造 `cfg.Tables` 或实现接口的 `Parse*` 方法，都不等于完成运行时注册。

## 关键约束与风险

- 生成器和表类的命名空间存在同名类型；用明确的 `cfg.` / `NexusFramework.GAS.ECS` 区分。空表、类型映射、缺少引用与 Timeline 参数路径需用实际工作流验证，不能照搬旧草稿所述的 Timeline 禁用状态。
- 默认 JSON 加载器不等价于生成的 Luban 加载器；不需要表格的宿主可直接注册配置。Luban 的构建期多源合并也不等于已交付一个运行时数据包注册器。
- Demo JSON 的提交路径、脚本默认输出和 Editor 设置并不一致，需由操作者统一选定；保留工具的路径差异，见[生成指南](../guides/G004-luban-workflow.md)。
- CLI/Agent/MCP 版本与 Unity 的 Luban 运行时依赖不是同一发布物。依赖的 Git URL 以宿主 manifest 及 lock 为准。仓库当前不再带项目级 Luban Skill；不要把历史技能验收当现行安装条件。

[配置生成源码入口](../implementations/I001-current-source-entrypoints.md#config) · [测试与历史证据](../tests/T005-project-verification.md#luban-checks)
