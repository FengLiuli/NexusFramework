# R005 Luban 工具链交付

## 内容清单

最后编辑版本：2.0.0

| 内容 | 状态 | 依据 |
|---|---|---|
| CLI、校验、诊断与 schema 的交付边界 | 已完成 | `43649f9`：核对仓库工具、版本戳和现行帮助；分项运行证据见 T005，不声称全部复验。 |
| MCP 与项目级 Skill 交付边界 | 正在进行 | 当前有 MCP 配置和产物，Skill 已移除；历史交付范围是否继续适用待裁决。 |
| 当前全量工具链验收 | 正在进行 | [本机隔离复验](#本机隔离复验)通过跨路径、完整 schema、坏表和 stdio MCP；101 份产物与主树逐字节一致，跨机器未验。 |

## 范围

- 项目工具链 → Luban

## 目标与边界

在不修改上游 Luban 源码的前提下，保留可调用的生成、校验和查表能力。工具版本以 [LUBAN_VERSION.txt](../../Tools/LUBAN_VERSION.txt) 为准，与宿主 Unity 的 Luban 包分开管理；Editor 导出菜单的既有缺陷不属于原接入任务的修复范围。

## 验收条件

### AC-R005-01 CLI 与生成

CLI 应能报告自身能力、校验仓库客户端配置，并生成预期代码及 JSON。保持同一输入、工具与参数时再用文件清单和内容比对判断回归，不将不同时间的表格变更算作工具回归。

### AC-R005-02 诊断与查询

能查询表及来源，并导出机器可读 schema；故意无效的表值应返回可定位到文件和单元格的结构化诊断。需要 MCP 时验证 `list_tables`、`describe` 和 `validate`，并记录接入方式与实际环境。当前分项证据见 [T005](../tests/T005-project-verification.md#luban-checks)。

## 本机隔离复验

Windows Git 工作区执行 `python -I Tools/verify-luban.py`，可追加一个带引号的 Luban Unity 包目录（未传则查找 `Library/PackageCache/com.code-philosophy.luban@*`，需唯一匹配）。[脚本](../../Tools/verify-luban.py)使用 Python 标准库、Git、.NET 8 运行时和 .NET 10 SDK。2026-12-12 实测 Python 3.14.5、SDK 10.0.300、包缓存 `061314200e`。固定当前 Demo 基线，表结构或样本位置变化需复核断言。

- 按 Git 跟踪清单复制**工作区当前字节**，不是 HEAD 克隆。两个空目录 `A`、`nested path/copy B` 只放三套工具、Demo 表工程、生成器及其 writer，不预填输出。每轮执行 `gen.bat` 后，临时宿主用包源码和新表类编译原版 `LubanConfigLoaderGenerator.Generate()` 并运行，替代菜单、日志、刷新及设置路径。未编译桥接产物、未启动 Unity。
- 两份 Agent 的 `capabilities`、`validate`、`list-tables`、`describe exgas.Tbasc` 和完整 client `schema` 报告一致，表来源均存在。schema v2：10 表、79 bean、0 enum；`result` 经 Python `json.dumps(sort_keys=True, separators=(',', ':'))` 规范化后 SHA-256 为 `43927569880dd2a6da74b8156a7fcaaaa9005b8b82baf7f97bb87a15808d353b`。
- 两份副本的 stdio MCP 均初始化成功，`list_tables`、`describe`、`validate` 报告与对应 CLI 一致。随后仅在副本中将 `#exgas.asc.xlsx` 的 `Sheet1!E4` 从整数 3 改成文本 `BAD_LEVEL`。Agent validate 均按预期退出 1，`ok=false`、`error.data.parse_failed`，文件、`[E4]`、`{exgas.asc}.Level` 和错误值均命中。
- **Demo 更新后脚本退出 0。** 两轮各生成 90 个表类、10 个 JSON 和 1 个桥接（37,964 字节），共 101 个文件，路径及字节均与主树一致，统一行尾前即为 `Checkout byte differences: 0 []`。[此前的生成偏差](../issues/IS003-luban.md#demo-生成内容偏差)已消除；同机换路径不代表跨机器或 Unity 验收。

## 本地包跨机复验

**本机输入复验（2026-12-13）。** Windows、Python `3.14.5`、`f52c54c` 加工作区。以默认锁定缓存生成 `%TEMP%\NFupm-1213a`；另用 `--compare` 生成 `NFupm-1213b`，后者不启动 Unity。两次静态模板、直接依赖检查通过，1,386 个输入路径和字节摘要一致，`inputs.json` SHA-256 为 `bbf7e5dff574df620d94973011c862c2bf974bcc2bdb4b1197c4dcfcfc23fd65`。同机换目录不算跨机。

**本机 Unity 验收。** `NFupm-1213a` 使用 Unity `2022.3.62f2c1`、`-batchmode -nographics`。`Config.xml` 48/48 通过；`Config.json` 记录超时（360.07 秒），未取得自然退出码，脚本返回 1 并停止。另核对锁文件：Core、Config、Luban 均为预期 `local` 路径，Test Framework 为 `1.1.33`。测试通过不等于进程签收。

在同批尚未启动的 `Gas` 项目中另行调用脚本 `run`，串行执行两组。锁文件中 Core、Config、ECS、GAS、GAS.Config 和 Luban 全部解析为 `file:../Local/<包名>`，Entities `1.3.15`、Test Framework `1.4.6`。`GasExplicit.xml` 1/1 通过（已安装模板 11 表、22 工作簿，校验、生成和 `--check`，22 份 JSON 为 `[]`），进程返回 0 / 188.13 秒。`Gas.xml` 19 通过、0 失败，仅跳过上述显式用例，进程返回 0 / 70.94 秒；其中官方常规 9 项、额外探针 10 项。保留同名 `.json` 与 `.log`，不将分组成功算作完整脚本成功。

[D017](../designs/D017-architecture-deferred-shutdown.md#独立宿主与外部协调接口)及[官方配置宿主](../tests/gas-config-onboarding-official.md)的通过记录使用 Config 源码，不替代本轮 [G008](../guides/G008-config-data-packs.md) 本地包验收。

在两个获授权的 Windows 环境分别准备相同 Git 工作区字节（包括未提交的交付文件）、Python 3.10+、Git、.NET 8 运行时、.NET 10 SDK、匹配 ProjectVersion 的已授权 Unity 与所需包源或缓存。`--luban` 指向同一锁定提交的可信 Unity 包目录，默认从主工程锁文件推导本地缓存路径；脚本检查名称和依赖版本，**不能证明任意输入目录的 Git 来源**。示例路径按机器替换，每次用仓库外不存在的短目录。

```bash
python -I Tools/verify-config-upm.py D:/NF-A --luban D:/Deps/LubanUnity
```

未传 `--unity` 时仅构造两个新项目，核对本地依赖、Config 一表模板、GAS 11 表及 22 份工作簿与模板 GUID，记录项目输入相对路径和逐文件 SHA-256 到 `inputs.json`。Config 只放对应测试和两份 Resources 夹具，Gas 放官方测试及三套生成工具；均不继承主工程 Library 或锁文件。将 A 的清单提供给 B，B 加 `--compare D:/Evidence/A/inputs.json`，有差异（含换行）先核实，不能以同机两个目录代替两机。

```bash
python -I Tools/verify-config-upm.py D:/NF-B --luban D:/Deps/LubanUnity --compare D:/Evidence/A/inputs.json --unity D:/Unity/Editor/Unity.exe
```

集中验收时 A 也应在新目录带 `--unity` 运行，可对照本机初始清单。依次检查 Config 常规至少 48 通过、GasExplicit 仅指定用例 1/1、Gas 常规至少 9 项来自 `GasConfigOfficialTests` 且只跳过已单独执行的显式用例。收紧该计数后重放三份 XML 均通过；在内存中将一项官方用例改为额外探针，保持总数不变，脚本按预期拒绝。每次核对本地包解析路径、XML 和 Unity 自然退出码 0；单次超时 360 秒即失败，保留同名 JSON、日志及已写出的 XML，失败后不继续。两机另存解析后的锁文件，对照 Unity 依赖版本、用例名和结果。

```bash
python -I Tools/verify-luban.py D:/Deps/LubanUnity
```

两机另执行上节 Demo 探针，保留版本、schema 摘要、101 件与同一基线的比对及 MCP 输出。宿主输入清单不包含 Demo 生成产物；若只通过行尾规范化，不能称为逐字节一致。当前未获第二台机器访问授权，无跨机结果；不涉及远程发布。

## 交付边界待裁决

旧要求包含六份仓库 Skill 和项目级 MCP；[历史任务](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/tasks/T004-luban-ai-toolchain.md)使用本机作用域验证了 MCP。当前仓库不分发这些 Skill，现行配置也不能直接跨机器复用。是否恢复团队分发、或正式收窄验收为 CLI 与可选本机 MCP，尚未决定；详情见 [IS003](../issues/IS003-luban.md#mcp-与-skill-交付边界)。
