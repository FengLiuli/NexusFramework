# T015 Config 本地文件读取验证

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| File 与既有来源回归 | 已完成 | 未发布工作区：Unity EditMode 最终 40 项通过，含 8 项 File 参数化用例。 |
| Addressables Catalog 与句柄 | 未开始 | 安装包命令被权限阻止，未运行真实 Addressables。 |

## 范围与结果

- `NexusFramework.Config` → 配置与数据包 → `FileDataPackSource`、`ResourcesDataPackSource`。

验证 [P001 数据源目标](../plans/P001-data-pack-delivery.md#依赖与阻塞)，实现见 [I012](../implementations/I012-config-file-source.md)。Windows / Unity `2022.3.62f2c1`，Luban Unity `1.2.0`。重新编译无错误，使用 Unity Pipeline `run_tests --mode editor --filter NexusFramework.Config.Tests --filter_type assembly --async_tests true`，`test_status` 报告 **37 通过、0 失败、0 跳过**。

| 检查 | 实际结果 |
|---|---|
| 同一正式生成输入换源 | 将 [ConfigDemo 的本体与覆盖](T014-config-production-onboarding.md)两个实际 JSON 复制至临时文件根。File 与 Resources 原始节点等价；File 注册后的实际行数为 3，`core:item.tonic` 上限为 24。 |
| 缺表、空表、JSON null、截断输入 | 分别报告 `MissingTableData`、成功空表、`InvalidTableData`、`LoadFailed`；加载失败包含文件名。 |
| 本地 I/O 与参数 | 用目录占用文件路径报告 `LoadFailed`，不冒充缺表。路径组成拒绝带 `../` 或文件扩展名的数据名。 |

## 文本输入复测

独立审查后新增拼接两个根、尾随逗号、非法前导零三个参数化用例：均报告 `LoadFailed`，本体行仍为 12。完整 Config EditMode 复跑 **40 通过、0 失败、0 跳过**；独立示例 PlayMode 同时复跑 1 项通过。文本校验在 File 与 Resources 共用入口，不改合并规则。

`package_add --identifier com.unity.addressables@1.21.21` 被权限拒绝；项目未安装 Addressables，未运行异步预取、真实 catalog 或句柄释放用例。这项仍阻塞最终交付，不计入 37 项通过。
