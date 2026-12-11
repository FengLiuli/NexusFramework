# T017 Config Addressables 本地 Catalog 验证

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 本地 Catalog、两包读取及句柄释放 | 已完成 | Unity PlayMode：真实本地 Bundle 与 Addressables provider，最终 5 项通过。 |
| 既有 Config 与独立 Demo 回归 | 已完成 | Config EditMode 40 项、正式 Demo PlayMode 1 项通过。 |

## 范围与复验

- `NexusFramework.Config` → 配置与数据包 → `AddressablesDataPackSource`。

验证 [P001 M4 数据源目标](../plans/P001-data-pack-delivery.md#依赖与阻塞)，实现见 [I014](../implementations/I014-config-addressables-source.md)。环境：Windows、Unity `2022.3.62f2c1`、Addressables `1.22.3`、Luban Unity `1.2.0`（锁定提交 `061314200e2f03307c4d90b448e1de7b85431905`）。未修改原有包安装、默认 Addressables Settings、Asset Groups 或加载模式。

在编译通过后，以 Unity Pipeline 运行：

```bash
unity command run_tests --mode playmode --filter NexusFramework.Config.Addressables.Tests --filter_type assembly --async_tests true
```

[夹具](../../Assets/Tests/ConfigAddressables/AddressablesDataPackSourceTests.cs)的 `PrebuildSetup` 从独立 Demo 复制真实生成的本体与覆盖 JSON，构建本地 `config_inputs.bundle`；`catalog.json` 由标准 `ContentCatalogData` 序列化到 `Temp/NfConfigAddressables/<唯一令牌>/`，在 PlayMode 从文件重建定位器并经真实 `AssetBundleProvider` 和 `BundledAssetProvider` 取 `TextAsset`。夹具用隔离 ResourceManager，并清理自己的临时文件；不需要事先生成或挂载默认 Catalog。

## 实测

首次运行 3 项通过。审查后补了缺 provider 和寻址回调重入释放的用例；重新编译无错误后，最终 **5 项通过、0 失败、0 跳过**。

| 验证项 | 实际结果 |
|---|---|
| 同一真实表的本体与覆盖 | 两包异步预取后通过正式示例的 `RegisterAll` 注册，借同一读取和拒绝探针验证 3 行、堆叠值 `24 / 6 / 8` 及重复包诊断。未预取读表拒绝；重复预取同一表返回同一任务。 |
| 缺地址、加载及格式失败 | 定位器无地址诊断 `MissingTableData`；Bundle 有效但内部资产不存在、坏 JSON、类型不符与未请求分别经同步 `Load` 进入 `LoadFailed`。没有回退为缺表。 |
| 句柄与适配器寿命 | 测试对真实操作另持一个引用。适配器完成并释放后，释放测试引用后句柄随即失效；已验证成功、资源操作失败以及加载中释放适配器三个分支。自定义地址可重定向，释放后不可再读取。 |
| 审查回归 | `TextAsset` provider 缺失时，在启动坏 Bundle 依赖前结束并记录错误；寻址委托重入释放源时，ResourceManager 未建立操作。 |

最终已有 `NexusFramework.Config.Tests` **40 项 EditMode** 和独立 `NexusFramework.Config.Demo.Tests` **1 项 PlayMode** 均通过。仅对 Editor 中的本地 Catalog 和其中使用的 provider 作结论；未验证远程 Catalog 或 Player。IL2CPP 已移出本期验收，见 [T016](T016-config-player-probes.md#取消项与验证边界)。
