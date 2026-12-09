# R005 Luban 工具链交付

## 内容清单

最后编辑版本：2.0.0

| 内容 | 状态 | 依据 |
|---|---|---|
| CLI、校验、诊断与 schema 的交付边界 | 已完成 | `43649f9`：核对仓库工具、版本戳和现行帮助；分项运行证据见 T005，不声称全部复验。 |
| MCP 与项目级 Skill 交付边界 | 正在进行 | 当前有 MCP 配置和产物，Skill 已移除；历史交付范围是否继续适用待裁决。 |
| 当前全量工具链验收 | 未开始 | 未重跑逐字节对比、完整 schema、错误数据及跨机器接入。 |

## 范围

- 项目工具链 → Luban

## 目标与边界

在不修改上游 Luban 源码的前提下，保留可调用的生成、校验和查表能力。工具版本以 [LUBAN_VERSION.txt](../../Tools/LUBAN_VERSION.txt) 为准，与宿主 Unity 的 Luban 包分开管理；Editor 导出菜单的既有缺陷不属于原接入任务的修复范围。

## 验收条件

### AC-R005-01 CLI 与生成

CLI 应能报告自身能力、校验仓库客户端配置，并生成预期代码及 JSON。保持同一输入、工具与参数时再用文件清单和内容比对判断回归，不将不同时间的表格变更算作工具回归。

### AC-R005-02 诊断与查询

能查询表及来源，并导出机器可读 schema；故意无效的表值应返回可定位到文件和单元格的结构化诊断。需要 MCP 时验证 `list_tables`、`describe` 和 `validate`，并记录接入方式与实际环境。当前分项证据见 [T005](../tests/T005-project-verification.md#luban-checks)。

## 交付边界待裁决

旧要求包含六份仓库 Skill 和项目级 MCP；[历史任务](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/tasks/T004-luban-ai-toolchain.md)使用本机作用域验证了 MCP。当前仓库不分发这些 Skill，现行配置也不能直接跨机器复用。是否恢复团队分发、或正式收窄验收为 CLI 与可选本机 MCP，尚未决定；详情见 [IS003](../issues/IS003-luban.md#mcp-与-skill-交付边界)。
