# P004 / GAS 普通 Cue 播放条件验收

基线 `a2cbd4e8462eeab07a9e2f0b5565dd8f1774b010` 加本轮[修复及测试](../implementations/gas-cue-tag-conditions.md)。Windows Unity `2022.3.62f2c1`，协调工作区 EditMode 批处理。

- 修复前：3 项中 2 项通过、1 项失败。生产 World 已挂载子 Tag，父级播放要求应命中，但 `ECCuePlayable` 仍未启用。禁止 Tag 与旧宿主精确匹配用例保留作对照。原始证据 `Temp/p004-cue-red.xml`。
- 修复后：筛选 `NexusFramework.ECS.Tests|NexusFramework.GAS.Tests`，**242/242 通过**，0 失败、0 跳过、0 不确定，退出码 0。包含生产父级命中、禁止 Tag 拦截、旧宿主精确匹配三项。原始证据 `Temp/p004-cue-retry.xml` 和 `Temp/p004-cue-retry.log`。
- 首次发起修复后回归时，红测进程尚未退出，Unity 报项目锁（退出码 21），未执行测试。释放本轮自有进程占用后复跑，上述终态通过。

本轮验证普通 Cue 播放条件，不覆盖专用免疫 Cue、持续 Cue 的完整生命周期、Demo PlayMode 或未合入的即时冷却修复。
