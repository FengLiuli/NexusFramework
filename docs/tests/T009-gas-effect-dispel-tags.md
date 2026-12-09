# T009 GAS 按 Tag 驱散回归

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 生产驱散筛选、发布和多实例清理 | 已完成 | 2026-12-08，新增生产回归 5 项通过，指南中的堆叠复现转为通过。 |
| 旧映射兼容与模块回归 | 已完成 | 2026-12-08，GAS / ECS EditMode 回归通过。 |

## 范围

- NF.GAS → Effect、Attribute 与 MMC → `SRemoveEffectWithTags`、`SRemoveEffectFromAscBuffList`、`GameplayEffectHelper`
- NF.GAS → Carrier、Tag 与桥接 → `BattleTags`、`SingletonGameplayTagMapExtension`

## 环境与结果

Windows，Unity `2022.3.62f2c1`，未发布工作区（HEAD `e67dd01`，运行同一工作区的 Core/ECS/GAS，不是发布标签 API）。对应 [I006 实现](../implementations/I006-gas-effect-dispel-tags.md)。使用 Unity Pipeline 编译，最终 `failed=false`、`errors=[]`；异步执行 EditMode 过滤组。

| 用例 | 步骤与预期 | 实际结果 |
|---|---|---|
| 生产多效果驱散 | 同一个目标加五种持续效果，另一个目标加匹配效果。用父级 Tag、跨资产和授予标签的 `all`、`any`、基于授予子标签的 `none`，同一步重复提交驱散。封口后仍读上次发布，下一次开帧回执完成；属性重算后只撤销命中项。 | **通过**。目标 HP `102 → 92`，另一角色保持 `42`；只产生一次有效移除通知；两个目标缓冲各剩 3、1 个存活效果。再移除固定 Tag 后，未命中效果授予的同名 Tag 仍在。 |
| 同一步驱散和叠加 | 已有旧栈时，同一步提交驱散和同 `StackingCode` 的新效果，对按目标聚合、按来源聚合各验证一次。旧标签应消失，新标签及属性应保留。 | **通过（两种策略）**。HP `45 → 51`；修复前两项均稳定复现新标签丢失。 |
| 边界与兼容字段 | 未登记的正向 Code 无命中；使用 `tags` 别名传空条件时匹配所有已有候选。 | **通过**。均有成功回执，只有空条件的用例实际撤销了修饰和 Tag。 |
| 旧宿主父级匹配 | 在没有 `BattleTags.Context` 的夹具中施加带子 Tag 的效果，用旧 `tags` 字段指定父级。 | **通过**。目标缓冲清空且效果实体已销毁。 |
| [G007 实际配方](../guides/G007-gas-recipes.md#dispel-recipe) | 提取示例的原样配置，运行临时 Editor 驱动；先施加两次，提交瞬时驱散，封口后状态仍在，首个驱散发布时消失。 | **通过**。重跑了 [T008](T008-developer-guides.md) 对应的历史失败场景，未用自然到期替代驱散。 |

| 过滤组 | 通过 | 失败 | 跳过 / 不确定 |
|---|---:|---:|---:|
| `NexusFramework.GAS.Tests`（含 10 项生产回归、旧 EffectTag/EffectPipeline/Stacking 等） | 167 | 0 | 0 / 0 |
| `NexusFramework.ECS.Tests`（按程序集） | 42 | 0 | 0 / 0 |

首次验证中，空条件和组合条件用例都未生效：瞬时结算可能在驱散读取前移除请求的效果实例标记。显式把驱散调度到瞬时结算、持续效果入列之前后，复测通过。代码审阅补充同一步叠加场景：两个测试先复现新状态丢失，再修正堆叠查找并复测通过。未在本轮迁移其他效果 Tag 条件。

未执行 Play Mode、独立 UPM 安装或 Player/IL2CPP。本记录不改变旧 Git 标签或 T008 的历史结果。
