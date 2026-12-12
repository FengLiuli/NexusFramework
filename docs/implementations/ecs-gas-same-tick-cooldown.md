# 生产 GAS 同 tick 共享冷却修复

在 [D/E 生产宿主探针](ecs-gas-de-production-host.md) 基础上增量修改 8 个现有 C# 文件，新增本实现和独立验收记录各 1 个，无删除。即时任务的施加与免疫按任务实际触发时的实时目标 Tag 判定，不追溯同 tick 后续变更。

- `STryActivateAbility` 在生产 `BattleTags` 上下文内维护当前激活轮次的 `CooldownPass`。`AbilityLogicBase` 只在 `ActivateAbility` 回调内持有该轮引用，退出后释放。`TaskDoCooldown` 经 `ApplyCooldownToOwner` 把真实请求加入原 GE 管线，并把已触发的请求交给当前轮次；轮次外时间轴任务不产生预占。
- `SCheckApplicationRequiredTags`、`SCheckImmunityTags` 和 `SCheckEffectActive` 提取单目标判定供两个时点复用。拒绝的请求直接标记 `CEffectDestroy`，不进入普通应用；通过的实例记录 `CTriggeredCooldown`，后续 GE 不重新解释已经判定的条件。没有持续时间、未通过持续条件或只合并到已有栈的实例不提供新冷却来源。
- `SCheckEffectStacking` 复用现有来源/目标查找，在原堆叠阶段按触发顺序落实已选中的即时冷却栈，然后处理普通栈；普通效果组不提前运行。后续技能专用冷却检查合并实时 Tag 与本轮已确认会授予的冷却标签；实际挂载、生命周期、Cue、快照和回执仍由原管线负责。旧 ECS 宿主和普通效果保留原路径。
- `ProductionGASRegressionTests` 保留原即时红测、延后对照和 D 用例，新增条件、免疫、持续条件、非共享和满栈拒绝情形。
