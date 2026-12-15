# T027 EmberheartDemo 技能数值与事件验收

**结果：真实场景 Play Mode 与 29 MP 负例通过；GAS/ECS 过滤组共 241 项通过，0 失败、跳过或不确定。**

环境：Windows、Unity `2022.3.62f2c1`，独立工作树 `sleepy-engelbart-e495c2`，HEAD `a2cbd4e8462eeab07a9e2f0b5565dd8f1774b010`。用 Unity Test Framework 的 EditMode 入口执行；场景用例通过 `EnterPlayMode` 切换到 Play Mode，并加载真正的 `Assets/Demo/Scenes/EmberheartDemo.unity`。使用 `SimulateQ` / `SimulateF1` 调用与按键相同的场景入口，不模拟物理按键或用日志代替数值核对。

| 阶段 | 实测结果 | 本地证据 |
|---|---|---|
| 原始生产代码 + 场景探针 | 场景就绪，玩家/敌人创建成功，但四个 Demo 技能逻辑未注册；Unity 将启动 Error 判为红测，未到火球数值断言。 | `Logs/p004-emberheart-baseline.xml` / `.log` |
| 只补 Demo 注册 | 四个逻辑查找成功后，四条空参 Error 出现；仍未到火球数值断言。 | `Logs/p004-emberheart-registered.xml` / `.log` |
| 注册并传 `XParamNone`，尚未扣费 | 一次请求、一次成功激活、一次玩家 HP 事件。F1 初值玩家 HP/MP `500/200`、敌 HP `500`；施法后 `450/200`、敌 HP `500`，没有 MP 变化，费用断言失败。 | `Logs/p004-emberheart-params.xml` / `.log` |
| 完整修复 | 一次 `Skill #1001 requested.`、一次 `✓ Fireball`、一次玩家 HP `500 → 450` 和 MP `200 → 170` 事件；F1 确认最终 `450/170`，敌人 HP 保持 `500`，无敌人 HP 事件，无空参 Error。 | [最终 XML](../../Logs/p004-emberheart-final.xml) / [日志](../../Logs/p004-emberheart-final.log) |
| 费用负例 | 使用真实 `DemoGameArchitecture` 配置把玩家初始化到 29 MP；发布成功回执后没有激活或属性事件，HP `500`、MP `29` 不变。 | 最终 XML：`FireballDoesNotActivateWhenManaIsBelowConfiguredCost` |

最终使用启用图形设备的 Unity 批处理：`-runTests -testPlatform EditMode -testFilter 'NexusFramework.GAS.Tests|NexusFramework.ECS.Tests'`。原始日志仅为本工作树产物，不纳入版本控制。

未验收 Player 构建、物理输入、其他三个技能的数值、`GASAttributeBindable` 的重绑及初值契约，或同 tick 冷却。对应 [实现记录](../implementations/p004-emberheart-fireball.md)。
