# 生产 GAS 同 tick 共享冷却复验

环境：Windows，Unity `2022.3.62f2c1`，本独立工作树自己的 `-projectPath`，带图形设备的 `-batchmode -runTests -testPlatform EditMode -testFilter 'NexusFramework.GAS.Tests|NexusFramework.ECS.Tests'`。未操作协调侧 Editor。实现见[独立记录](../implementations/ecs-gas-same-tick-cooldown.md)。

## 结果

2026-12-11：**247/247 通过，0 失败、0 跳过、0 不确定**。NUnit XML `Logs/ecs-gas-cooldown-retest.xml`，日志 `Logs/ecs-gas-cooldown-retest.log`。首轮编译遇到 Entities `WithAll` 泛型实参数过多（CS0305）；调整查询声明后复测。修复前 `Logs/ecs-gas-de-final.xml` 的 241/242 留作失败证据，原回归预期未改。

| 场景 | 实测 |
|---|---|
| 原立即共享冷却红测 | 同步两份成功投递回执只产生一次实际成功激活、一个活跃技能，30 Mana 扣到 23；发布才可见冷却。 |
| 同 tick 稍后才获前提 Tag | 两个技能均激活，后者授予子标签并通过父标签条件；只存在后一技能创建的活跃冷却，前一技能不追溯。 |
| 免疫匹配 | 两个技能均实际激活；无冷却标签、无持续实例。 |
| 持续条件不满足 | 两个技能均实际激活；两个非活跃效果实例存在但无冷却标签。 |
| 非共享冷却 | 两个技能均激活，各自冷却标签及活跃实例都存在。 |
| 已有满栈拒绝 | 两个技能均激活；原栈仅一层、无冷却标签、无新增标签来源或实例。 |
| 时间轴延后 | 同 tick 均激活，且在任务帧前未扣费、未产生冷却，任务帧到点后按原配置发布。 |
| D 生产根与级联 | 继续通过。 |

同 tick 用例读取 `GlobalTimer` 证明只推进一步，单独断言封口和发布后的事件、回执与属性；不把投递成功视为施法成功。本轮未运行 PlayMode、Player/IL2CPP、独立 UPM 或实际 Luban 数据，也没有将现有的编辑器结果外推到这些环境。
