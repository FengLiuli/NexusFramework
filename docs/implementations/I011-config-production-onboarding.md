# I011 Config 正式生成与独立 Demo

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 通用初始化、生成和差异报告 | 已完成 | 未发布工作区：复用 M3 生成约定，提供任意业务构建目录的 CLI。 |
| 独立 Config Demo | 已完成 | 未发布工作区：独立场景使用本体和覆盖包的共用生成入口，配套 PlayMode 用例。 |

## 范围

- `NexusFramework.Config` → 配置与数据包 → Excel 项目模板、生成工具、独立接入示例。

## 实际改动与遗留

从 `Tools/ConfigResourcesFixture/generate.py` 提取 Luban schema/导出、行绑定和安全输出同步至正式 CLI；旧夹具脚本保留 M2/M3 的本体入口，并调用同一实现。模板包含两个工作簿、两个 `luban.conf`、共享 XML 和构建期 `config-pack.json`。正式 Demo 工程从未存在的 `Tools/ConfigDataPackDemo/` 目录初始化，生成物定向输出到 `Assets/ConfigDemo/`。业务构建配置不是运行时包清单；不改生产 GAS 的 loader 和 Demo 宿主。

`init` 只创建缺失模板文件。`generate` 按业务配置的低到高顺序从隔离目录导出，检查覆盖表及列契约，生成本体强类型入口和纯数据覆盖入口。Unity 侧只调用入口，不编写逐包配置胶水。正式输出目录自动记录已有产物及其文本摘要；生成前检查越界、路径冲突、同名手写或手改内容，不覆盖冲突文件、不删除旧文件或 Unity `.meta`。写入前在各目标目录准备完整新内容及原文件备份，逐文件替换失败时按反序恢复；恢复失败保留备份并给出路径，不承诺跨进程断电原子性。`diff` 给出表级新增/移除/变更列及出现/消失的行键；列不兼容会拒绝覆盖，行键差异只报告，不等同于运行时删除。现阶段限定 `ID:string`、`is_void:bool` 和非空 `string`、`bool`、`int`。

独立 Demo 使用 Core 初始化 `TableModel`，调用生成入口，输出实际合并值和 `AlreadyRegistered` / `WrongRowType` 诊断。没有运行战斗、内容包编排或迁移 GAS。File、Addressables、Player 和成本不计入此切片。

## NF 组件代码索引

- [config_data_packs.py](../../Tools/ConfigDataPacks/config_data_packs.py) · `initialize`、`collect`、`sync`、`compare`：模板、生成校验和有归属的产物更新入口。
- [模板配置](../../Tools/ConfigDataPacks/Template/config-pack.json) · `target`、`packs`、`codeDir`、`dataDir`：由工具消费的业务构建参数。
- [ConfigDemoRunner.cs](../../Assets/ConfigDemo/ConfigDemoRunner.cs) · `Verify`：从同一注册引导验证真实数据和两类诊断。
- [CreateConfigDemoScene.cs](../../Tools/ConfigDataPacks/Unity/CreateConfigDemoScene.cs) · `Create`：只创建独立示例场景，不修改全局 Build Settings。
- [test_config_data_packs.py](../../Tools/ConfigDataPacks/test_config_data_packs.py) · `ConfigToolTests`：独立临时工程中的模板保留、再生成、列及键差异、拒绝覆盖手写文件。
- [ConfigDemoPlayModeTests.cs](../../Assets/Tests/ConfigDemoPlayMode/ConfigDemoPlayModeTests.cs) · `GeneratedMultisourceDemoSceneReportsValuesAndDiagnostics`：在 PlayMode 驱动场景探针。
