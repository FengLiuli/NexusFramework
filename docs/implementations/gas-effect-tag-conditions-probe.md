# GAS 效果 Tag 条件迁移

共同基线：`493d8071b9aac831f8a74af9472815b2b8342387`。对应 [IS002 的现行快照问题](../issues/IS002-gas.md#snapshot-effect-tag-conditions)。

## 实际改动

此切片共 8 个文件：修改 4 个运行时源文件和 2 个测试源文件，新增本实现记录和[独立验收记录](../tests/gas-effect-tag-conditions-baseline.md)，删除 0 个文件。不修改共享状态文档、配置桥接、通用 `ECSTagService`、帧发布或关闭协议。

| 文件 | 成员与职责 |
|---|---|
| [`BattleTags.cs`](../../Assets/NexusFramework.ECS/Battle/BattleTags.cs) | `EvaluateRequirement` 优先使用当前 World 的 `Context.Has` 查询目标；没有生产上下文时用旧 `AscEvaluateTagRequirement`。生产路径继续通过 `ECSTagService` 读取实时附件与父级匹配，不从已发布快照查询。 |
| [`SCheckApplicationRequiredTags.cs`](../../Assets/NexusFramework.ECS/Battle/Execution/System/GameplayEffect/Operation/CheckApply/SCheckApplicationRequiredTags.cs) | `OnUpdate` 每次更新选择查询后端，条件不满足时拒绝施加。 |
| [`SCheckImmunityTags.cs`](../../Assets/NexusFramework.ECS/Battle/Execution/System/GameplayEffect/Operation/CheckApply/SCheckImmunityTags.cs) | `OnUpdate` 同样选择查询后端，但条件满足才拦截。 |
| [`SCheckEffectActive.cs`](../../Assets/NexusFramework.ECS/Battle/Execution/System/GameplayEffect/Operation/CheckActive/SCheckEffectActive.cs) | `OnUpdate` 切换查询，不改变对激活或失活阶段的分流，以及没有持续条件时的激活。 |
| [`ProductionGASRegressionTests.cs`](../../Assets/Tests/Runtime/ProductionGASRegressionTests.cs) | 使用生产 `GASArchitecture`、载体批操作、效果命令与帧发布。条件探针区分激活、保留但未激活、拒绝；同帧探针在上一份公开快照仍无标签时提交标签与效果；多来源探针经现有 ECS 失活标记撤销效果来源。 |
| [`EffectTagTests.cs`](../../Assets/Tests/ECS/EffectTagTests.cs) | `OngoingRequirementUsesLegacyTagHierarchyWithoutBattleContext` 使用旧宿主区分持续条件命中父级或不命中时的激活状态。 |

## 执行链与行为边界

`GASArchitecture.RequestApplyEffect` 提交命令；`BattleRuntime` 安装当前 World 的 `BattleTags.Context`，并通过 `BattleSystemSchedule.Install` 装配三个检查器。旧实现读取 `BFixedTag` / `BTemporaryTag`；生产 World 的真实 Tag 附件由 `ECSTagService` 管理，旧 Map 是兼容占位。迁移后，每个检查器只在没有生产 Context 时获取旧 Map；两者均不存在时仍跳过。施加和免疫的 `OnUpdate` 移除 Burst 属性以读取托管 Context，原调度位置保留。

`all` 要求每项命中，非空 `any` 至少命中一项，`none` 不得命中任意项；空组不限制。`Context.Has` 不指定来源，任一匹配来源存续即命中，固定和效果来源各自撤除。继续使用编译后的 `TagRequirementData`，未改配置字段或兼容别名。持续条件仍只在收到 `WipCheckActiveEffect` 时评估，不增加逐帧重新检查，也不新增免疫 Cue 或公开效果撤销接口。
