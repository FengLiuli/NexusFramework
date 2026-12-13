# P004 持续 Cue 的 World 与目标绑定

生产宿主的效果配置用无参构造生成 Cue，原本未向它提供当前 World 的 EntityManager 和表现对象解析器。`GameplayCueBase.Play` 随后会用默认 EntityManager 访问实体。效果配置与直接创建入口现在都绑定创建实体的 EntityManager；没有显式提供解析器时，从同 World 的战斗上下文取得。无上下文时不借用别的 World。

`ProductionGASRegressionTests` 在两个不同角色间施加持续效果，检查绑定的真实 GameObject 是否分别收到一次启动和一次停止，持续中不提前停止。

## 持续 Cue 强制终止（R013 E）

`ConfCueOnTick` 为效果创建专属 Cue 实体。暂时失活时 `SStopCueOnTick` 只停止播放，保留实体供重新激活。来源或目标 ASC 销毁、宿主退出会经 `ReclaimCarrier` 回收效果，由 `SCueDestroy.DestroyCue(terminate: true)` 在解绑前对仍在播放的 Cue 调用 `OnDeactivate`，随后移除目标绑定、调用 `OnDestroy` 并释放实体。普通驱散走 `SDestroyEffects.OnUpdate`，原先只释放 Cue 实体列表，列表中的持续 Cue 会留到角色或宿主回收时。

效果最终销毁时仅对 `CCueOnTick` 始终启用实体回收，驱散与自然到期共用现有强制终止逻辑。若显示阶段已停止播放，`ECCuePlaying` 为禁用状态，不会重复通知。其余事件型 Cue 的回收策略和暂时失活路径不变。

## 附加施加条件与免疫边界（IS002）

本次仅使用现有 `ConfApplicationCondition.tags`，非空时按目标必须满足全部标签解释，与 `ConfApplicationRequiredTags` 取交集；未配置、null 或空数组不增加限制。生产宿主复用 `BattleTags` 的层级匹配，旧宿主沿用旧 Map。没有扩展到任意谓词或表格配置。

`SCheckApplicationRequiredTags` 先于免疫检查执行，拒绝时移除实例并标记销毁，不进入免疫分支。无需注册占位系统。即时冷却的 `CooldownPass.Resolve` 已调用同一个 `Allows`，拒绝时不会预占共享冷却，不改变技能激活、正常费用或时间线触发时点。

[R013 E](../requirements/R013-ecs-carrier-extension.md) 明确“不新增免疫 Cue”，因此保留免疫阻断，不发送专用反馈。若要引入一次性免疫反馈，需先确认是否扩大范围，以及反馈由被拒效果还是免疫来源配置、播放到哪个对象、是否涵盖即时冷却拒绝。

待统一验收：`ProductionGASRegressionTests` 的 `AdditionalConditionRequiresAllTargetTags`、`EmptyAdditionalConditionDoesNotBlock`、`RejectedConditionLeavesSharedCooldownForSecondAbility`，并复跑已有 `SameTickImmediateCooldownOnlyBlocksForItsOwnSuccessfulApplication` 的 `Immune` 分支。本轮未启动 Unity、未执行测试。
