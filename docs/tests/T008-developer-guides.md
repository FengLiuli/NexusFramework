# T008 开发者手册示例验收

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 指南示例编译和工作区主流程 | 已完成 | 2026-12-08：Unity Editor 编译及运行结果见下表。 |
| 按 Tag 驱散与 Luban 参数结构 | 已完成 | 2026-12-08：驱散断言失败；已记录缺陷。生成类型的显式参数映射通过。 |
| 发布包、场景与完整表格工作流 | 未开始 | 本轮执行环境仅为仓库已打开的 Editor。 |

## 范围

- NF.Core → 架构与消息 → Architecture、Controller
- NF.Core → Carrier 与 Trait → BaseCarrierService
- NF.ECS → 批次与快照 → ECSRuntimeService
- NF.GAS → 技能与效果 → GASArchitecture、BattleRuntime
- NF.GAS → 配置与代码生成 → LubanConfigLoaderGenerator、XParamFiller

## 执行环境与方法

2026-12-08，Windows，Unity `2022.3.62f2c1`，未发布工作区（HEAD `e67dd01`，使用工作区 Core/ECS/GAS，不是 HEAD 的发布 API）。用 Unity Pipeline 的 `run_script --dry_run true` 编译从 G002 / G003 / G004 / G005 提取的主要类型与脚本，诊断为空。再用临时驱动直接运行这些架构的主逻辑。ECS 首帧示例以普通类执行相同 `Start` 方法；GAS 以手动步长封口和发布，不模拟 MonoBehaviour 输入或 PlayerLoop。所有驱动放在忽略的 `Temp/`，没有改动游戏、场景或测试源码。

| 用例 | 操作与预期 | 结果 |
|---|---|---|
| [Core 消息与绑定](../guides/G002-core-quickstart.md#把场景输入与-ui-绑定到会话) | 初始化一个带 `ScoreModel` 的会话，绑定渲染委托，发送 `AddPoints(3)`，解绑后再次写入。应只渲染 `0`、`3`。 | **通过**。解绑后未刷新。 |
| [Core 数值与存档](../guides/G002-core-quickstart.md#保存与恢复托管载体) | 创建有 Tag 的玩家，挂 `HealthTrait`，添加基础 `+10` 和乘 `2`，读 `220`；序列化、恢复并用新句柄读取同样的数值与 Tag。 | **通过**。旧、新句柄不同，恢复数据正确。 |
| [ECS 首帧](../guides/G005-ecs-snapshot.md#first-frame) | 跨两个提交创建并初始化机器人；封口仍读不到，下一次开帧后回执成功且读 `12`；销毁直到下一次开帧才可见。 | **通过**。验证 Trait 副本、发布时点和销毁后标签反查。 |
| [GAS 最小闭环](../guides/G003-gas-quickstart.md#最小闭环按-space-扣-25-hp) | 注册示例配置、创建 ASC、发布后读 HP `100`，手动提交同一技能并推进，封口后仍读 `100`。期待发布事件和快照均读到 `75`。 | **通过**。验证技能请求与属性发布，不含实际按键。 |
| [GAS 时间轴和冷却](../guides/G007-gas-recipes.md#timeline-recipe) | 使用 G007 配置；第 2 相对帧发布 `75 / 23`；冷却时第二技能的回执成功但不激活；冷却消失后的第二次施放应发布 `50 / 16`。 | **通过**。初始 `100 / 30`，两次扣费和伤害按时出现。 |
| [堆叠效果授予与自然到期](../guides/G007-gas-recipes.md#effect-recipes) | 施加两次效果 `22`，角色匹配授予 Tag、不匹配资产 Tag；继续推进，在至多 65 个逻辑步内自然到期并发布。 | **通过**。验证公开 Tag；没有用 Tag 推断精确层数。 |
| [按 Tag 提前驱散](../issues/IS002-gas.md#snapshot-dispel) | 施加两次效果 `22`，再施加 `ConfRemoveEffectWithTags { all = new[] { 42 } }`，在自然到期前推进三个逻辑步。应立刻撤销目标上唯一的同名有效标签。 | **失败**。断言 `Dispel did not remove mark state`；自然到期是独立复测用例，不代表驱散修复。 |
| [Luban 短名及参数](../guides/G004-luban-workflow.md#给项目增加一个多态参数) | 注册 `ALApplyEffect` 短名，断言同名参数类型；构造实编译的 `cfg.ALApplyEffect`，输入 `{"Param":{"IDs":[21]}}`，验证外层无 `IDs` 字段，使用 `row.Param` 填充后应读到 `[21]`。 | **通过（映射分项）**。本用例不调用标签内旧 loader 或整表生成流程；[未解包问题](../issues/IS003-luban.md#nested-ability-param)由生成器源码与实际生成类型对照确认。 |

## 未执行

未重新安装已发布组合、未新建独立三包宿主、未运行 Demo/场景 UI、未执行 Player 或 IL2CPP 构建；未重新导出全套表并用新生成桥接完成真实表到 ASC。目录及锚点检查以工作区文件、固定 Git 标签内容为准，不是网络可用性测试。
