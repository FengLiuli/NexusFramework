# NexusFramework.All

**3.0.0-pre.1** · [Git 安装依赖](https://github.com/FengLiuli/NexusFramework/blob/all-v3.0.0-pre.1/Release/upm/all.json) · [Atlas 用法知识](Documentation~/index.md)

All 固定九个配套模块的版本，无独立运行时代码。通过 Git 安装时，请合并整份 [All 依赖片段](https://github.com/FengLiuli/NexusFramework/blob/all-v3.0.0-pre.1/Release/upm/all.json)。

在仓库根目录运行 `python -I Tools/generate-upm-manifest.py all`。把结果中 dependencies 的条目合入使用者工程的 Packages/manifest.json，保留原有依赖。默认使用固定修订的 Luban，已有本地副本时可传 `--luban <目录>`。Inventory 不在默认目录时传 `--inventory <目录>`。缺少来源或版本不符会报错，不应提交缺项清单。

| 需要的能力 | 传给生成器的参数 | 直接使用的入口 |
|---|---|---|
| 普通载体与事件 | core | Architecture.RegisterCoreDefaults |
| 表与图鉴 | config | TableModel、PresetBuilder |
| 库存与存档 | inventory | InventoryService |
| 帧级批处理 | ecs | ECSRuntimeService |
| 技能、结算与效果 | gas | GASArchitecture |
| 表桥接战斗 | gas config | GasTableConfiguration，预设桥 GameplayCatalog 需配套新版 Config |
| 单独的资源、文本或视图 | asset、localization、presentation 三选一 | AssetService、LocalizationCatalog、PresentationView |
| 本地内容启停 | content | LocalPackRuntime、LocalContentHost |
| 全部模块 | all | 项目选择要装配的服务 |

可同时列出多个参数，例如 `inventory gas`。Config 的 Addressables 预取需要另行选择对应版本。只安装 All 不会自动创建运行时架构、启用内容包或安装可选的 Addressables。

## 试用 All 3.0 本地预览

以下步骤用于完整源码仓库与独立的 Unity 2022.3 消费工程。使用前备份清单、锁文件、存档和程序集定义。

1. 在仓库根目录运行 `python -I Tools/stage-upm-preview.py TestResults/AllPreview`。输出目录须为新路径。工具会核对工作树依赖，复制十包，改写副本中的版本及内部依赖，在 `preview.json` 记录两套摘要和预览号。
2. 将 `TestResults/AllPreview/manifests/all.json` 中的 `dependencies` 条目合并到消费工程清单。仅接入战斗与配置时用 `gas-config.json`，仅接入库存与战斗时用 `inventory-gas.json`。每个单包也有独立片段。保留无关依赖，清理旧来源冲突。片段使用本机绝对路径，试用期间保留输出目录。换机或移动目录后重新生成。
3. All 应解析出十个 `com.nexusframework.*` 本地包，逐个核对锁中的路径、对应目录的 `package.json` 与 `preview.json`。Config 另需 Luban 1.2.0，默认 Git 修订为 `061314200e2f03307c4d90b448e1de7b85431905`。若使用本地 Luban，运行 `python -I TestResults/AllPreview/Tools/generate-upm-manifest.py all --luban <目录>` 重新生成片段。ECS 声明 Burst 1.8.19，请另记实际解析版本。
4. 在目标工程编译并运行自己的消费端用例。分开检查测试结果、Unity 退出码和运行日志。回退时一并恢复原来源、锁、代码和存档副本，再打开工程核对旧行为。

### 如何判断验证进程已完成

仓库的 `Tools/verify-all-upm.py`、`Tools/verify-gas-contracts.py` 和 `Tools/verify-config-upm.py` 默认给每次 Unity 进程 900 秒。可用 `--timeout` 指定总秒数，包含包解析、导入、编译、测试和退出。写出 XML 后不会重置期限。

先检查 XML 中的用例、失败和跳过项，再核对状态文件中的 `exit` 和 `timeout`。只有预期用例通过且进程自然返回 0，才算本轮通过。`xmlObservedSeconds` 记录首次观察到 XML 的用时，`afterXmlSeconds` 是此后到进程结束或超时的时间，包含结果收尾。若 `timeoutPhase` 为 `before_xml`，先看包解析、编译和用例日志。若为 `after_xml`，核对关停日志和仍在工作的线程。仅凭 `Cleanup mono` 无法确定原因。禁用 Burst 的结果只用于诊断。

### 从旧版升级

- Core、GAS 和 All 预览为 `3.0.0-pre.1`，ECS 为 `0.3.0-pre.1`。仅用载体和快照可独装 ECS。战斗调用者须显式安装 GAS。直接引用战斗类型、事件或公开签名中相关类型的 asmdef 要增加 `NexusFramework.GAS.Execution`。命名空间仍可为 `NexusFramework.GAS.ECS` 或 `NexusFramework.GAS.Events`。重新编译旧插件，核对反射及序列化中的程序集名。
- 先验证表、行及关联定义。在宿主 `OnInit` 注册标签层级和属性集，确保早于 World 安装。初始化完成后补登记会失败。核对缺失 ASC、重复授予来源、费用与激活结果。等待 `EndFrame` 后下一次成功开帧再读快照。用旧档验证域、稳定键和同一对象中的多处引用。
- Config 与 Content 预览为 `0.2.0-pre.1`。旧表桥可继续使用，`GameplayCatalog` 需含预设能力的 Config。升级前检查行键、编码和重复字段。旧 Content 自带的文本与宽表程序集已移入 Localization，须同时替换旧 Content 并引入 Asset 和 Localization，避免同名程序集冲突。
- Asset、Localization、Presentation 和 Inventory 预览为 `0.1.0-pre.1`。部分工作树清单与历史包同号，旧版 Core 缺少新版 Cue 契约，旧版 Config 缺少预设类型。即使版本号相同也应核对路径和内容，避免将历史标签混入这套本地快照。

<!-- BEGIN TRANSITIONAL APIS（由扫描器生成，勿手改） -->

## Transitional APIs

| API | Replacement | Removal | Migration |
|---|---|---|---|

<!-- END TRANSITIONAL APIS -->
