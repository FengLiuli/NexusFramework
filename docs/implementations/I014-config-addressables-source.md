# I014 Config Addressables 数据源

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 可选 Addressables 适配与预取 | 已完成 | 独立适配程序集，沿用 Config 的输入规则和同步注册契约。 |
| 本地 Catalog 集成夹具 | 已完成 | 真实 AssetBundle 与 Addressables provider；执行结果另记 T017。 |

## 范围与实际改动

- `NexusFramework.Config` → 配置与数据包 → `AddressablesDataPackSource`。

新增 4 个代码与 asmdef 文件，改动 1 个已有源文件，不计 Unity `.meta` 与治理文档。保留本工作区已安装的 Addressables `1.22.3`，未改包清单或锁文件。Core、Config 和既有 Demo 不增加 Addressables 引用。可选适配程序集与集成测试通过 asmdef 版本条件启用；目前仅在 `1.22.3` 上取证。

宿主注入已经加载的 `IResourceLocator`，默认地址为 `DataPacks/{packId}/{dataName}`，也可提供映射。`PreloadAsync` 合用同一来源与表的预取，并记录缺表、失败或已就绪行；预取任务完成表示输入已判定，不表示资产加载成功。适配器获取的 `TextAsset` 句柄由完成回调释放，取得文本后再解析。同步 `Load` 不查询 Catalog、不读 I/O、不等待；缺地址返回 CLR `null`，未准备、有地址但加载或类型/格式错误会进入 `TableModel` 的 `LoadFailed` 路径。释放适配器丢弃暂存的节点，未完成操作不被取消，但完成回调仍释放句柄且不保留结果。Catalog 和 ResourceManager 的生命周期由宿主负责。

审查后，预取先确认 `TextAsset` provider 再发起加载，避免 Addressables 1.22.3 在 provider 缺失且依赖失败时悬置父操作。寻址或 provider 检查回调重入释放时，不再启动新请求；已获取的句柄仍由完成回调释放。

两个正式 Demo 本体/覆盖的 Luban JSON 由测试在临时目录构建本地 AssetBundle，并使用标准 `ContentCatalogData` 的 JSON 往返及真实 `AssetBundleProvider` / `BundledAssetProvider`。不创建默认 Addressables 配置，不改现有项目 Asset Groups 或 PlayMode 模式。此次范围不含远程 Catalog、Player 或 IL2CPP 验证。

## NF 组件代码索引

- [AddressablesDataPackSource.cs](../../Assets/NexusFramework.Config/Integrations/Addressables/AddressablesDataPackSource.cs) · `PreloadAsync`、`CompleteAsset`、`Load`、`Dispose`：预取、释放及同步输入交接。
- [DataPackDataSources.cs](../../Assets/NexusFramework.Config/DataPackDataSources.cs) · `DataPackInput`：各文本来源共用标识校验与完整 JSON 解析，不扩张公开 API。
- [AddressablesDataPackSourceTests.cs](../../Assets/Tests/ConfigAddressables/AddressablesDataPackSourceTests.cs) · `LocalConfigCatalogFixture`：隔离的 Catalog 与本地 Bundle；用同一正式 Demo 验证实际合并，并观察成功、失败与销毁分支的引用释放。
