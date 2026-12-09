# IS003 Luban 导出与接入已知问题

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [导出路径与编辑器等待](#导出路径与编辑器等待) | 未开始 | `43649f9`，脚本、资源与编辑器入口静态核对。 |
| [示例表缺运行时逻辑配套](#示例表缺运行时逻辑配套) | 未开始 | `43649f9`，三个表内名称只定位到 `cfg` 数据类型；未做全链复测。 |
| [MCP 本机路径和 Skill 交付边界](#mcp-与-skill-交付边界) | 未开始 | `43649f9`，当前配置含绝对路径；项目级 Skill 已移除，需求待裁决。 |
| [生成桥接未解包部分技能参数](#nested-ability-param) | 未开始 | 按实际生成类型和填充入口核对；当前指南说明手写转换。 |

## 范围

- NF.GAS → 配置与代码生成 → GASSettingAsset、LubanConfigLoaderGenerator
- 项目工具链 → Luban

## 导出路径与编辑器等待

[gen.bat](../../Assets/Demo/Table/gen.bat) 默认写 `Assets/Demo/TableData` 并有 `pause`；[GASSetting 资源](../../Assets/Settings/GASSetting.asset) 指向 `Assets/DataGenerated/Luban/Json/GAS`，其配置项目路径也不是仓库实际表工程。已提交的 JSON 又在 `Assets/Demo/DataGenerated/Luban/Json/GAS`。[RunGenBat](../../Assets/NexusFramework.GAS/Editor/GASSettingAsset.cs#L37) 同步等待并重定向但不消费标准输出，不能作为稳定的无人值守入口。绕行办法见 [G004](../guides/G004-luban-workflow.md#导出与接入检查)。

## 示例表缺运行时逻辑配套

[ASC 表](../../Assets/Demo/DataGenerated/Luban/Json/GAS/exgas_tbasc.json) 的示例引用 1001–1003；[能力表](../../Assets/Demo/DataGenerated/Luban/Json/GAS/exgas_tbability.json) 对应的是 `ALMoveTo`、`ALUnitMove`、`ALUnitRotateByDrag`。仓库只定位到它们的 `cfg` 类型；[能力组件创建](../../Assets/NexusFramework.GAS/ECS/Ability/Component/Static/MCAbilityLogic.cs#L25) 找不到注册的运行时类型时不能挂载实际逻辑。验证应使用具有配套运行时类型的表，断言激活后的行为，而不是仅统计数组条目。

## MCP 与 Skill 交付边界

仓库仍提供 MCP 二进制和项目配置，但 `.mcp.json` 的绝对路径不能直接跨机器复用；未配置上游文档根时 `search_docs` 无法提供文档。历史交付里的 6 份项目级 Luban Skill 已随 `392f93a` 移除。当前按 [Tools README](../../Tools/README.md) 使用本机路径或直接调用 CLI；是否恢复团队接入和 Skill 的验收要求见 [R005](../requirements/R005-luban-ai-toolchain.md#交付边界待裁决)。

<a id="nested-ability-param"></a>

## 生成桥接未解包部分技能参数

短名及参数类型正确注册后，`ValidateConfigs()` 仍可能漏掉技能参数没有填充的情况。[生成器 `CreateAbilityLogicParam`](../../Assets/NexusFramework.GAS/Editor/CodeGen/LubanConfigLoaderGenerator.cs) 把整条逻辑 bean 传给 `XParamFiller.Fill`，且不检查返回值；[生成的 `cfg.ALApplyEffect`](../../Assets/Demo/Emberheart/GAS/TableClass/ALApplyEffect.cs) 将运行时需要的 `IDs` 放在 `Param.IDs`，整条 bean 没有对应字段。对同形状的配置可在宿主显式取出 `Param` 进行映射，或改走代码配置。[T008](../tests/T008-developer-guides.md)验证了解包后的字段映射，未完成正式桥接修复。
