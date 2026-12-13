# IS003 Luban 导出与接入已知问题

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [导出路径与编辑器等待](#导出路径与编辑器等待) | 脚本已修复，编辑器待验收 | 临时副本默认与显式输出均返回 0，损坏配置返回 1；未验收 Unity 菜单。 |
| [示例表缺运行时逻辑配套](#示例表缺运行时逻辑配套) | 已有配套实现 | Demo 已提供三个移动逻辑；隔离生成不验证运行时行为。 |
| [MCP 本机路径和 Skill 交付边界](#mcp-与-skill-交付边界) | 正在进行 | 两个临时路径已验证 stdio 调用，团队接入待裁决。 |
| [Demo 生成内容偏差](#demo-生成内容偏差) | 本机已解决 | 两套隔离输出与主树 101 份产物逐字节一致。 |
| [生成桥接未解包部分技能参数](#nested-ability-param) | 工作区已修复 | [T025](../tests/T025-p004-binding-cue-bridge.md) 使用真实生成类型验证 `Param.IDs`。 |

## 范围

- NF.GAS → 配置与代码生成 → GASSettingAsset、LubanConfigLoaderGenerator
- 项目工具链 → Luban

## 导出路径与编辑器等待

**Demo 导出。** [gen.bat](../../Assets/Demo/Table/gen.bat) 是 Demo 表工程的 Windows 兼容入口，不是 [ConfigOnboarding](../../Assets/NexusFramework.GAS/Editor/ConfigOnboarding/GasConfigOnboardingTools.cs) 的 Generate 流程。原脚本依赖当前目录，默认写 `Assets/Demo/TableData`，末尾 `pause`。现在以脚本位置解析工具和配置，默认 JSON 改为 `Assets/Demo/DataGenerated/Luban/Json/GAS`，保留第一个 JSON 目录参数，新增可选第二个表类目录参数，直接返回 Luban 退出码。隔离导出见 [G004](../guides/G004-luban-workflow.md#导出与接入检查)。

**2026-12-12 隔离复测。** 在含空格的临时根目录复制 Demo 表工程和 `Tools/Luban`，从根目录以 `cmd /d /c` 运行修复后脚本的同字节副本 `Assets/Demo/Table/export.bat`，关闭标准输入，单进程限时 60 秒。默认目录和显式指定两处含空格目录均返回 0，各生成 10 个 JSON、90 个 C# 文件，ASC 和能力表均可解析且非空。每轮成功后用 .NET 10 编译本轮表类并执行原版 `LubanConfigLoaderGenerator.Generate()`（临时宿主替代 Unity 菜单、日志、刷新及设置路径），两份桥接均为 36,085 字节且内容一致。仅将临时 `luban.conf` 改成 `{` 时返回 1，报告 JSON 未闭合，未创建指定输出目录。不代表 Unity 导入或桥接产物编译已验收。

**编辑器。** [GASSetting 资源](../../Assets/Settings/GASSetting.asset) 与新建设置默认值对齐 Demo。保留 [RunGenBat](../../Assets/NexusFramework.GAS/Editor/GASSettingAsset.cs#L39) 同步契约，菜单与窗口改为后台等待，防止重复启动；两路输出并发读取，失败报错，成功才刷新。自定义路径不自动迁移。

## 示例表缺运行时逻辑配套

[ASC 表](../../Assets/Demo/DataGenerated/Luban/Json/GAS/exgas_tbasc.json) 的示例引用 1001–1003；[能力表](../../Assets/Demo/DataGenerated/Luban/Json/GAS/exgas_tbability.json) 对应的是 `ALMoveTo`、`ALUnitMove`、`ALUnitRotateByDrag`。`43649f9` 时只定位到它们的 `cfg` 类型，当前 [DemoAbilities.cs](../../Assets/Demo/Architecture/DemoAbilities.cs#L41) 已提供对应实现。[能力组件创建](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/ECS/Ability/Component/Static/MCAbilityLogic.cs#L25) 找不到注册的运行时类型时不能挂载实际逻辑。验证应使用具有配套运行时类型的表，断言激活后的行为，而不是仅统计数组条目。

## MCP 与 Skill 交付边界

仓库仍提供 MCP 二进制和项目配置，但 `.mcp.json` 的绝对路径不能直接跨机器复用；未配置上游文档根时 `search_docs` 无法提供文档。历史交付里的 6 份项目级 Luban Skill 已随 `392f93a` 移除。当前按 [Tools README](../../Tools/README.md) 使用本机路径或直接调用 CLI；是否恢复团队接入和 Skill 的验收要求见 [R005](../requirements/R005-luban-ai-toolchain.md#交付边界待裁决)。

2026-12-12 [隔离脚本](../../Tools/verify-luban.py) 分别启动两份临时 `Luban.Mcp.dll`，仅对子进程传入由副本根目录计算的 `LUBAN_AGENT_DLL`、`LUBAN_DLL`。两次 stdio 初始化均成功，`list_tables`、`describe`、`validate` 返回的 report 均与对应 CLI 一致。未使用桌面端注册、未验证其他机器或 `search_docs`，不改变项目配置。

## Demo 生成内容偏差

**2026-12-12 更新后复验。** 主树更新 5 个源工作簿和 6 份 JSON 后，[本机隔离复验](../requirements/R005-luban-ai-toolchain.md#本机隔离复验)退出 0。两个目录的 MCP 报告均与 CLI 一致，101 份生成文件与主树逐字节一致，无需统一行尾。未验证跨机器复现或 Unity 运行时行为。

**更新前。** 两轮输出一致，但与当时工作区相比有 5 个文件在统一 CRLF 后仍不同。四个 JSON 解析结果不同，行数（生成 / 工作区）：`exgas_tbability` 3 / 7、`exgas_tbasc` 3 / 3、`exgas_tbgameplayeffect` 2 / 1、`exgas_tbtimelineability` 1 / 0。`LubanConfigLoader.cs` 为 37,964 / 36,085 字节；复验期间工作区生成器有并行修改，大小仅代表该轮快照。其余 96 个文件逐字节一致。

**主树合并样例。** `DemoAbilities.cs` 提供 1001–1003 对应的移动逻辑，1004–1006 由 ECS 提供。六项均授予 ASC 0（等级 3、Tag 200、属性集 2），ASC 1、2 等级均为 1，集 3 增加属性 1。GE 1002 修饰集 2 的 HitPoint 2；GE 1001 保留周期引用，补 GE 9001 每次扣集 2 的 Stamina 18 一点。历史 2001–2004 仅定位到 cfg 类型，保留为 `##` 注释行，不导出、不给 ASC 2，依赖旧 ID 的宿主不能直接使用当前样例。

<a id="nested-ability-param"></a>

## 生成桥接未解包部分技能参数

[生成的 `cfg.ALApplyEffect`](../../Assets/Demo/Emberheart/GAS/TableClass/ALApplyEffect.cs) 把 `IDs` 放在 `Param.IDs`，旧桥接却直接读取逻辑 bean，得到空数组。工作区的[生成器](../../Assets/NexusFramework.GAS/Editor/CodeGen/LubanConfigLoaderGenerator.cs)已解包 `Param`，无该字段时仍读平铺数据；填充失败时拒绝无效技能并在校验阶段报告。实际生成入口的正例见 [T025](../tests/T025-p004-binding-cue-bridge.md)。这不补齐示例缺少的运行时逻辑。
