# Tools — Luban AI 工具链

最后编辑版本：2.0.0

本目录存放从 [Luban](https://github.com/focus-creative-games/luban) 源码构建的生成器、模板、查询工具和本机可选的 stdio 服务。

团队基线为命令行、模板、示例输入和导出脚本。运行仓库中的 DLL 需要 .NET 8 运行时。本地 MCP 集成单独配置，早期规划的六项项目技能没有随当前 Git 树提供。

## 目录

| 目录 | 用途 | 入口 |
|------|------|------|
| `Luban/` | 主生成器 | `dotnet Tools/Luban/Luban.dll` |
| `Luban.Agent/` | Agent CLI（校验 / 查表 / describe） | `dotnet Tools/Luban.Agent/Luban.Agent.dll` |
| `Luban.Mcp/` | 可选的 MCP Server（stdio） | 在客户端按当前检出路径配置 |

版本与来源记录在 [`LUBAN_VERSION.txt`](LUBAN_VERSION.txt)。

## 在独立机器上对照生成结果

在 Windows 工程根目录操作。使用同一输入快照、项目锁中的 Luban 运行时、Python、Git 和 .NET 8 运行时。验证器编译面向 `net10.0` 的临时生成器宿主，因此该步骤还要 .NET 10 SDK。Unity 编辑器另按 `ProjectSettings/ProjectVersion.txt` 选择。

1. 在基准机运行 `python -I Tools/verify-luban.py --cli-only --report TestResults/LubanCompare/base.json`。默认找本地 Unity 缓存中的 Luban 包，也可传解开的包目录作为位置参数。工具在两条临时路径使用相同的实际输入，校验故意损坏的 E4 单元格，生成并核对表类、JSON 和桥接文件。
2. 在另一台机器用相同版本和工作树输入，取得上一步生成的报告。运行 `python -I Tools/verify-luban.py --cli-only --compare "<基准报告>" --report TestResults/LubanCompare/other.json`。新报告路径须未被占用。对照输入摘要、schema、故障诊断与统一换行后的输出，另列逐字节差异。保留两台机器各自的工具版本和执行记录。去掉 `--cli-only` 可追加本机 stdio 对照。
3. 编译实际 Unity 桥接时运行 `python -I Tools/verify-emberheart.py --unity "<Unity.exe 路径>"`，等进程自然退出，检查 5 个 EditMode 用例。将打印出的完整隔离工程目录传给 `python -I Tools/verify-emberheart-export.py "<隔离工程目录>" --unity "<Unity.exe 路径>"`。后者会在该副本加观察点、创建自定义好坏输入路径、触发实际菜单与窗口按钮。窗口需要图形设备，不能加 `-nographics`。保留两个阶段的输入摘要、XML、日志、退出码和此前的失败批次。

两条本机目录验证的是迁移路径。报告匹配本身不能证明另一台设备实际运行过，也不能证明团队客户端已配置 MCP。

## 重建

```bat
Tools\build-luban.bat
```

默认从 `D:\Work\CSharp\luban` 构建，可传入自定义源码目录：

```bat
Tools\build-luban.bat D:\path\to\luban
```

前置依赖：.NET SDK 8+。

脚本会依次：构建三个项目 → 断言 `Templates/` 完整性 → 删除 `.pdb` → 写版本戳 → 跑 `capabilities` 冒烟自检。

> `build-luban.bat` **刻意保持纯 ASCII**。cmd.exe 按 OEM 代码页（本机 936/GBK）读取 .bat，
> 非 ASCII 注释会被解码成乱码并破坏解析。修改时请勿加入中文。

## 为什么三个路径必须显式配置（不要依赖相对回退）

`Luban.Mcp` 的 `LubanTools.ResolveAgentDll()` 回退链是：

```
AppContext.BaseDirectory + "../../../../Luban.Agent/bin/Release/net8.0/Luban.Agent.dll"
```

产物放在 `Tools/Luban.Mcp/` 时，四层 `..` 依次是 `Tools\` → `NexusFramework\` → `Work\Unity\` → `Work\`，
最终解析到 `D:\Work\Luban.Agent\bin\Release\net8.0\Luban.Agent.dll` —— **不存在**。
`LUBAN_DLL`（同样 4 层）与 `LUBAN_DOC`（6 层）同理失效。

该公式是为上游 `luban_examples/Tools/` 的目录形状定制的，与本仓库布局不兼容。
因此 `.mcp.json` 的 `env` **显式给出绝对路径**，不依赖回退。
（env 缺失时报错是明确的：`Luban.Agent.dll not found. Set env LUBAN_AGENT_DLL.`）

## MCP 注册

**克隆到新机器或更换仓库路径后**需重新注册（绝对路径会失效）：

```bash
claude mcp add --scope local luban \
  -e "LUBAN_AGENT_DLL=<repo>/Tools/Luban.Agent/Luban.Agent.dll" \
  -e "LUBAN_DLL=<repo>/Tools/Luban/Luban.dll" \
  -- dotnet "<repo>/Tools/Luban.Mcp/Luban.Mcp.dll"
```

上例只影响相应客户端的本机配置。先核对路径和客户端授权，保留已有自定义值。工具链验证不会替你修改客户端配置。

暴露的工具：`list_tables`、`get_schema`、`describe`、`validate`、`generate`、`search_docs`。

调用约定（以本仓库为例）：

| 工具 | 参数 |
|------|------|
| `list_tables` / `validate` | `conf: <repo>/Assets/Demo/Table/luban.conf`、`target: client`（或 `all`） |
| `get_schema` | 同上，可选 `nameFilter` |
| `describe` | 同上，加 `name: exgas.Tbasc`（表全名 / bean 名 / 枚举名） |
| `generate` | 传完整 CLI 参数；会**自动补** `--errorFormat json` |

### 关于 `search_docs`

**本仓库不可用**（未设置 `LUBAN_DOC`）。调用返回：

```json
{ "ok": false, "message": "Docs root not found. Set env LUBAN_DOC to luban-doc/docs or pass docsRoot." }
```

这是预期行为，不是故障。需要查 Luban 行为时，改读 `Tools/Luban/Templates/**.sbn`（模板即产出结构）
或用 `-c schema-json` 导出结构。

## 升级与配置生成

切换上游源码版本后，重跑 `Tools\build-luban.bat` 并核对版本戳。`cfg.*` 的形状变动可能影响 GAS 桥接；按[现行生成指南](../docs/guides/G004-luban-workflow.md)在专用目录预览并比较输出，再重生成桥接、复验编译、运行 EditMode 并验证宿主 ASC 流程。当前仓库不分发 `.claude/skills/luban-*`；是否恢复该项交付见 [R005](../docs/requirements/R005-luban-ai-toolchain.md#交付边界待裁决)。
