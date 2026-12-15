# NexusFramework Config

从 Luban 导出的 JSON 读取类型化配置，并按来源优先级合并。适用于物品、战斗规则、关卡参数等静态定义；不持有玩家存档或运行中实体状态。

## 版本与依赖

本工作区清单仍声明 `0.1.0-pre.1`，以保留现有 All 和外部 Inventory 的精确依赖。这里说明 P006 在研源码；它不同于已发布的 `config-v0.1.0-pre.1` 标签。下一版本拟为 `0.1.0-pre.2`，尚未调整工作区发行号，也未创建对应标签或发布。

本工作区依赖 NexusFramework Core `2.2.0` 和 Luban Unity Runtime `1.2.0`（仓库固定提交 `061314200e2f03307c4d90b448e1de7b85431905`）。最低 Unity 版本声明为 `2022.3`，不代表所有平台已通过验证。

独立读表不需要 ECS、GAS、Content 或 Addressables。消费方 asmdef 显式引用 `NexusFramework.Config` 和其代码直接使用的 `NexusFramework`、`Luban.Runtime`。使用 Addressables 来源时，宿主另装 `com.unity.addressables`（`[1.22.3,2.0.0)`），并引用随包提供的 `NexusFramework.Config.Addressables`。不使用该来源时无需安装。GAS 和 Content 的可选 Config 适配由各自的包提供。

Unity Git 包不能仅凭传递依赖的版本号找到 Git URL；宿主应为 Core、Luban 与 Config 明确指定来源，并核对 `Packages/packages-lock.json` 中的来源和提交。候选版不使用虚构的 Git 标签。生成工具在仓库的 `Tools/ConfigDataPacks`、`Tools/Luban` 和 `Tools/Luban.Agent`，不随运行时包分发。

## 启动与生命周期

宿主先初始化含 `TableModel` 的架构，再按优先级升序登记包；同级按登记顺序。`Accepted` 表示包的标识和优先级已保留，不等于所有表成功。表验证通过后逐表提交：失败表不会修改已有结果，同包后续表仍可结算。宿主检查必需表与合并后的业务引用，再发布可用会话。纯数据覆盖替换完整行，不新建表；外来源键须命中同表既有键，废除记录保留键供后续恢复。

读表按精确类型与完整字符串键（例如 `core:item.tonic`）；`WrongRowType` 可取 `RequestedRowType` / `ActualRowType`。读视图借用行值，不是可编辑快照；架构关闭后旧视图为空，重建不会复活旧视图。Model 不释放宿主提供的默认源；Memory 节点、Addressables 源与 Catalog 由调用方管理。只实现 `IArchitecture` 的宿主须自行延后关闭，等整包登记退出再清理。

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
