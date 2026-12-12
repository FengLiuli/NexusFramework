# R013 D/E：生产 GAS 宿主验收

基线：独立工作树的 HEAD 等于 `a2cbd4e8462eeab07a9e2f0b5565dd8f1774b010`，已通过祖先核验。验收依据为 [R013 / AC-R013-03](../requirements/R013-ecs-carrier-extension.md#ac-r013-03-gas-权威数据与回归)；实现另见 [本线实现记录](../implementations/ecs-gas-de-production-host.md)。

## 已有证据与缺口

- D：`BattleRuntimeTests` 已验证 ECS 专用宿主的根重用、代次冲突、源销毁回收和 World 隔离；此前 [T007](T007-ecs-carrier-foundation.md) 没有该场景的生产 `GASArchitecture` 端到端证据。
- E：T007 与 `ProductionGASRegressionTests` 已证明同 tick 扣费争用、时间轴原有任务时点、共享冷却阻挡后续逻辑步及自然到期后再施法。它们不能证明同 tick 的第二次判定能看见第一次激活触发的共享冷却。

## 本轮实测（2026-12-11）

Windows，Unity `2022.3.62f2c1`。独立工作树用自己的 `-projectPath` 启动带图形设备的批处理 Unity，`-runTests -testPlatform EditMode -testFilter 'NexusFramework.GAS.Tests|NexusFramework.ECS.Tests'`。未使用协调侧 Editor，也未以 Demo、PlayMode、Player、实际 Luban 表或独立 UPM 代替本轮验收。

最终 NUnit XML：`Logs/ecs-gas-de-final.xml`；日志：`Logs/ecs-gas-de-final.log`。**242 项，241 通过、1 失败、0 跳过、0 不确定。** 失败为下表的立即冷却回归，断言原样保留。首次启动因项目 NUnit 未暴露 `Assert.Multiple` 产生 CS0117，无可用结果；改为联合状态断言后初次运行 240/242，另一个失败为 D 夹具误把 World 实体总差集当根。改用 Carrier 实体映射后复测，D 通过。

| 项 | 可观察契约 | 实测 |
|---|---|---|
| **D 根、不串扰与级联** | 启用前后同一 Carrier ID 和 `Entity`，仅一份 ASC 根和同一已发布属性值；在有活跃时间轴技能、已应用跨角色持续效果、零步长保留的效果请求时销毁源，同时使旧根的同帧激活请求冲突。 | **通过**。销毁前快照还可查询；发布后根、技能、费用原型、关联效果和待处理效果实体均消失，Carrier 类型索引、Tag 反查及表现对象双向映射清理。同 World 的无关持续效果、效果缓冲、+3 HP 和独立标签保持；销毁后的后续更新没有旧根激活。并行生产宿主的同号 Carrier 保留独立 World、Mana 和双向激活事件隔离。 |
| **E 立即冷却** | 同一逻辑步的两次申请均投递成功；两个技能冷却标签相同，30 Mana 足够两次各 7。原定激活时启动冷却时，只允许一次成功激活，活跃数 1，发布后 Mana 23。观察 `GlobalTimer` 恰好加 1；封口未发布时仍无新标签、事件或扣费。 | **失败**。同一执行帧、一个 tick、两份投递回执成功，且冷却标签在发布后存在；但实际两次成功激活、两个活跃技能、Mana 16。失败不是跨 tick 观测，也不是缺费或批次拒绝。 |
| **E 延后冷却对照** | 两个申请同 tick 均通过，初次发布无冷却且 Mana 仍为 30；冷却和扣费不提前，必须等时间轴第 2 帧。 | **通过**。两次激活，任务前无冷却及属性变更通知；到配置帧发布后标签出现，Mana 降到 16。 |

## E 阻塞与最小修复边界

当前时序为 `STryActivateAbility` 在 `SGAbility` 一次遍历完待判定技能；其中 `TaskDoCooldown` 仅通过 `ApplyGameplayEffectTo` 排入 `WipInstantiateEffect`。实际授予标签的 `SEffectAddGrantedTags` 要等之后的 `SGEffect`，故第二次 `CheckCooldownReady` 读不到已经触发、尚未应用的共享冷却。

最窄修复范围是生产激活判定与同一技能已触发冷却的效果生效边界：让已触发且符合施加条件的冷却在下一次资格判定前可见，保留原有 GE 生命周期、标签来源及公开快照/通知时点；不要把未到时的时间轴任务当成保留锁，不要全局提前推进效果组，也不要改批次回执语义。运行时未改，E 尚未验收通过。

本 D 用例不覆盖持续 Cue 回调、效果授予的技能、原生内存泄漏检测，也不单独宣称第二 World 的效果或 Tag 隔离已验证；E 未重复验收 R013 的其他玩法和表格内容。
