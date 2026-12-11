# I012 Config 本地文件来源

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 本地 File 数据源 | 已完成 | 未发布工作区：依现有 `IDataPackDataSource` 提供同步读取，测试结果另记 T015。 |
| Addressables 适配与 Catalog | 未开始 | Addressables 包安装未获权限；本切片无替代假实现。 |

## 范围与实际改动

- `NexusFramework.Config` → 配置与数据包 → `FileDataPackSource`、`ResourcesDataPackSource`。

一个现有运行时文件修改、一个测试文件新增，不计 `.meta`。File 与 Resources 共用路径标识校验、表文本转换。`FileDataPackSource` 仅按指定根目录和数据名读取，不扫描其他目录，不跟踪包状态，也不保存合并缓存。只捕获缺文件或缺目录，其他 I/O 或解析失败由 `TableModel` 原有 `LoadFailed` 路径处理。根目录及符号链接/重新解析点由宿主选择，本适配器不承担内容沙箱。Resources 的路径与表语义不变。

正式审查发现 SimpleJSON 会忽略一些无效文本边界，因而两种文本源在建立节点之前共享完整 JSON 语法检查：拒绝相邻根、尾随逗号、非法数字等，并限制嵌套深度为 128。注册/覆盖入口不变；有效的 JSON 非数组仍由表入口按结构拒绝。

Addressables 安装 `com.unity.addressables@1.21.21` 被本地权限阻止，未修改项目包清单，不用 Memory 源假冒 Addressables。保留 D014 已确认的异步预取、显式释放及同步注册边界，等待实际包可用后验证本地 catalog 和真实句柄。

## NF 组件代码索引

- [DataPackDataSources.cs](../../Assets/NexusFramework.Config/DataPackDataSources.cs) · `FileDataPackSource.Load`、`DataPackInput`：本地文件读取与两源共用的表输入规则。
- [FileDataPackSourceTests.cs](../../Assets/Tests/ConfigDataPacks/FileDataPackSourceTests.cs) · `FileDataPackSourceTests`：正式 Demo 导出换源、缺与坏输入、无效定位参数。
