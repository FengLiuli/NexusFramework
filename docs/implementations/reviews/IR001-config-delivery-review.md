# IR001 Config M4 现有交付代码独立审查

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 架构、扩展性、可读性和中文注释审查 | 已完成 | 独立只读审查，复核发现后修正并执行工具、EditMode、PlayMode 及 Mono。 |
| Addressables 扩展复核 | 已完成 | 独立审查预取、主线程与句柄；修复两处生命周期问题并回归。 |

## 范围与检查结果

- `NexusFramework.Config` → 配置与数据包 → `TableModel`、行绑定、已有来源及生成发布工具。

基线 `0e085f2` 上的未发布工作区。按 [AC-R006-07](../../requirements/R006-data-pack-config.md#ac-r006-07-实现质量审查) 独立走读，原审查发现两项需要修复的问题。修复后以对应回归重新取证；原审查覆盖当时已有实现，不含后续 Addressables；补充复核见下文。实现审查不替代 IL2CPP 验收。

| 审查维度 | 结论与证据 |
|---|---|
| 架构和提交边界 | [TableModel](../../../Assets/NexusFramework.Config/TableModel.cs) 的 `RegisterDataPack` 先判定包级接受，再逐表读取、暂存、提交。失败不发布半表；来源异常以表诊断返回。修复文本源可接受拼接根的问题；验证旧行不被坏覆盖改写（[T015](../../tests/T015-config-file-source.md)）。 |
| 扩展性 | [T013](../../tests/T013-config-cross-domain-tables.md) 记录第二领域不改核心的实际比对；[T015](../../tests/T015-config-file-source.md) 对照 File 与 Resources 读取同一正式导出。数据源、生成和合并分开；Addressables 异步预取见补充复核。 |
| 可读性与职责归组 | 行契约在 [DataPackRowBinding](../../../Assets/NexusFramework.Config/DataPackRowBinding.cs)，输入语法在 [DataPackDataSources](../../../Assets/NexusFramework.Config/DataPackDataSources.cs)，来源排序和合并状态在 Model。生成工具将预检、暂存和发布分开，写入失败会回滚；[工具回归](../../tests/T014-config-production-onboarding.md)验证不会混留新 C# 和旧 JSON。 |
| 手写公共 API 的中文说明 | 注册、废除、表失败隔离、缺表与空数组均有中文说明。修正两处缓冲 API 的 `ArgumentNullException` 契约与文本源失败说明，见 [TableModel](../../../Assets/NexusFramework.Config/TableModel.cs) 和 [数据源](../../../Assets/NexusFramework.Config/DataPackDataSources.cs)。 |

## 发现和处置

1. 拼接两个根数组时，SimpleJSON 可能只保留后一个数组并让坏文件覆盖有效表。现在 File 与 Resources 共享单根 JSON 语法验证；拼接根、尾随逗号及非法数字回归通过。
2. 生成前预检无法避免写入中途失败。现在先暂存全部替换内容和备份；中途失败恢复已发布的原文件并移除新文件，恢复失败保留备份路径。通过注入中途替换失败核验恢复。该机制不宣称停电级全目录原子性。

现有实现的四项检查和上述修正已复核。IL2CPP 验证已[移出本期范围](../../tests/T016-config-player-probes.md#取消项与验证边界)，本审查不提供该后端的兼容证据。

## Addressables 补充复核

独立审查沿 [AddressablesDataPackSource](../../../Assets/NexusFramework.Config/Integrations/Addressables/AddressablesDataPackSource.cs) 的寻址、预取、完成回调与同步 `Load` 追踪线程与句柄责任。发现两处边界并修正：缺 `TextAsset` provider 时在创建 Bundle 依赖前拒绝；寻址/定位过程中重入释放时不再发起请求。成功、真实加载失败及加载中释放三条路径都用独立操作引用验证句柄释放。`Load` 仅访问暂存结果，不触发同步等待。[T017](../../tests/T017-config-addressables-source.md) 记录审查后的 5 项本地 Catalog 实测。
