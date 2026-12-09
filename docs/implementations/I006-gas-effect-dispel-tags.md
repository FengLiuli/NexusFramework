# I006 GAS 快照宿主按 Tag 驱散

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 接入生产 Tag 映射并修正多效果清理 | 已完成 | 驱散匹配统一使用效果的 `all` / `any` / `none` 语义，按 World 选择映射，按实体身份移除缓冲项。 |

## 范围

- NF.GAS → Effect、Attribute 与 MMC → `SRemoveEffectWithTags`、`SRemoveEffectFromAscBuffList`
- NF.GAS → Carrier、Tag 与桥接 → `BattleTags`、`SingletonGameplayTagMapExtension`

## 实际改动

修复 [IS002 按 Tag 驱散](../issues/IS002-gas.md#snapshot-dispel)。生产宿主的 `SingletonGameplayTagMap` 不保存真实 Tag Code 映射，驱散现在用当前 World 的 `BattleTags.Context` 比较 Code。未装配生产上下文的旧宿主仍使用其旧 Tag 表。筛选对象是目标效果实例；其资产 Tag 和授予 Tag 均参与匹配，其他只存在于角色身上的标签不参与。保留旧的 `tags` 别名及空条件行为。

驱散在 `SGApplyEffect` 中先于瞬时结算和持续效果入列：瞬时结算会清除驱散请求的实例标记，持续效果列表只按当前已有项筛选。选中的效果去重后进入原有的失活、移除与销毁阶段；不直接编辑发布快照或卸载其他来源的 Tag。清理目标的效果列表时逐个按实体身份找当前索引，不再反向使用不同实体查询顺序得到的一组旧索引。按目标和按来源的堆叠查找都跳过待移除效果，防止同一步的新施加请求被并入即将移除的旧栈。

## NF 组件代码索引

- [SRemoveEffectWithTags.cs](../../Assets/NexusFramework.ECS/Battle/Execution/System/GameplayEffect/Operation/Apply/SRemoveEffectWithTags.cs) · `OnUpdate` 选取目标效果，并提交失活和移除标记。
- [SingletonGameplayTagMap.cs](../../Assets/NexusFramework.ECS/Battle/Execution/Tag/Component/SingletonGameplayTagMap.cs) · `EffectEvaluateTagRequirement` 复用效果 Tag 条件，选择生产上下文或旧映射比较。
- [BattleTags.cs](../../Assets/NexusFramework.ECS/Battle/BattleTags.cs) · `Context.Matches` 根据当前 World 的 Code 与运行时 Tag 映射比较层级。
- [GameplayEffectHelper.cs](../../Assets/NexusFramework.ECS/Battle/Effects/GameplayEffectHelper.cs) · `GetStackingEffectByTarget` / `GetStackingEffectBySource` 跳过待移除效果。
- [SRemoveEffectFromAscBuffList.cs](../../Assets/NexusFramework.ECS/Battle/Execution/System/GameplayEffect/Operation/Remove/SRemoveEffectFromAscBuffList.cs) · `OnUpdate` 按效果身份从目标缓冲移除条目，避免误删相邻项。

## 未变更

无新增公开 API；没有迁移施加、免疫、持续条件或技能 Tag 检查的其他路径，也没有回写已发布标签。
