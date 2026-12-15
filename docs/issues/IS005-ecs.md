# IS005 NexusFramework.ECS 已知问题与架构风险

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 性质与证据 |
|---|---|---|
| [E01 效果配置含空项可导致整帧故障](#e01) | 未开始 | 输入校验缺陷，静态追踪至 `Faulted` |
| [E02 未映射的初始标签被静默跳过](#e02) | 未开始 | 输入校验缺陷，挂载失败未反映在回执中 |
| [E03 单帧固定步长追赶次数无上限](#e03) | 未开始 | 调度风险，时间策略待定 |
| [E04 通用快照直接读取战斗组件](#e04) | 未开始 | 分层耦合，不是程序集循环依赖 |
| [E05 World 扩展只支持单个内部实现](#e05) | 未开始 | 扩展限制，是否需要多模块共存待确认 |
| [E06 公开的 EntityManager 可绕过帧写入边界](#e06) | 未开始 | 封装风险，未确认实际误用 |
| [E07 同步接口不能区分能力缺失与操作失败](#e07) | 未开始 | 已有契约限制，不是同步写入漏实现 |
| [E08 单项变化触发整行快照投影](#e08) | 未开始 | 分配和序列化成本待量化 |
| [E09 战斗属性访问需要两次线性查找](#e09) | 未开始 | 属性集规模与访问频度待测 |
| [E10 批量回收战斗角色重复扫描 World](#e10) | 未开始 | 销毁与关闭耗时待测 |
| [E11 大规模 Carrier 的内存和帧耗时缺少本次实测](#e11) | 未开始 | 容量验证，不能据此认定性能不达标 |

## 范围与证据边界

- NF.ECS → World 与 ECS 执行 → `ECSRuntimeService`
- NF.ECS → ECS Carrier、Trait 与索引 → `ECSCarrierService`
- NF.ECS → 通用属性、规则与 Tag → `ECSCarrierService`、`ECSTagService`
- NF.ECS → 批次与快照 → `ECSRuntimeService`、`CarrierSnapshot`
- NF.GAS → 架构与 ECS 调度 → `GASArchitecture`、`BattleRuntime`
- NF.GAS → Carrier、Tag 与桥接 → `BattleTags`、`ECSTagService`
- NF.GAS → Effect、Attribute 与 MMC → `BattleAttributes`、`SDestroyEffects`

审查基准：`0db5221`，工作区 [ECS 包清单](../../Assets/NexusFramework.ECS/package.json) 标记为 `0.2.0-pre.1`，依赖 Core `2.2.0`、Entities `1.3.15`。仅核对该提交对应的源码、契约和测试用例，未在 Unity 中复现或运行基准，不推断其他发布标签均受影响。以下复核步骤和预期不是已执行结果，也不代表已决定改动接口、拆包或重写存储。

本页跟踪 ECS 包内的通用运行时与 `Battle/` 执行路径。既有 GAS 问题沿用 [IS002](IS002-gas.md)，跨模块待办沿用 [IS004](IS004-development-backlog.md)。

## 输入与回执

<a id="e01"></a>
### E01 效果配置含空项可导致整帧故障

**触发与影响。** 在已安装战斗扩展的宿主中，对有效战斗目标提交 `ApplyEffect`，配置为 `new GameplayEffectComponentConfig[] { null }`。数组本身非空且长度为 1，入口允许入队。封帧时 `EffectExecution.Enqueue` 逐项调用加载方法，遇到空项抛出异常，清理原型后重新抛出。`EndFrame` 捕获异常并调用 `FailPublication`，本帧封口批次收到 `PublicationFailed`，运行时进入 `Faulted`，无法继续开帧。影响不限于这条效果请求。

**预期与复核。** 对照 `GrantAbility` 的逐项校验，分别提交仅含空项、有效项后接空项的数组，并在同帧提交无关的合法操作。无效效果应被拒绝或单项失败，合法操作仍可发布，下一帧能正常推进。临时绕行：提交前校验全部配置项，发现空项时拒绝整条效果请求，不要过滤后执行残缺配置。

依据：[BattleRuntime.cs](../../Assets/NexusFramework.ECS/Battle/BattleRuntime.cs#L38)（`ApplyEffect`、`EffectExecution.Enqueue`） · [帧故障处理](../../Assets/NexusFramework.ECS/ECSRuntimeService.Frames.cs#L187) · [技能入口对照](../../Assets/NexusFramework.ECS/Battle/BattleRuntime.Abilities.cs#L11)。

<a id="e02"></a>
### E02 未映射的初始标签被静默跳过

**触发与影响。** 安装战斗标签映射后，以一个已映射和一个未映射的标签 Code 构造有效 `BattleActorDefinition`，走 `CreateConfigured` 或 `EnableConfigured`。`BattleTags.Context.Add` 对未知 Code 返回 `false`，`EnableActor` 忽略 `AddFixed` 返回值。其余步骤成功时，启用项仍返回 `Succeeded`，实际角色缺少标签，后续技能和效果条件可能与配置不符。

**预期与复核。** 在写入属性、标签、技能之前识别未知 Code，不能将缺失必需标签的启用操作报告为成功。分别检查新建和已有根实体的启用回执与发布快照；已有同名固定标签不能误判为未知 Code。创建和启用是两个操作，不假定批次整体回滚。临时绕行：宿主提交前用安装时的标签目录核对全部初始 Code。

依据：[角色定义与启用](../../Assets/NexusFramework.ECS/Battle/BattleRuntime.Configuration.cs#L126) · [标签映射与挂载](../../Assets/NexusFramework.ECS/Battle/BattleTags.cs#L84) · [宿主装配](../../Assets/NexusFramework.GAS/GASArchitecture.cs#L40)。

## 调度与模块边界

<a id="e03"></a>
### E03 单帧固定步长追赶次数无上限

[BattleRuntime.Execution.Advance](../../Assets/NexusFramework.ECS/Battle/BattleRuntime.cs#L139) 在剩余时间足够且宿主未关闭时持续调用 `_logic.Update()`。例如固定步长为 `0.02` 秒，宿主一次传入 `10` 秒时，需要在一次封帧内推进约 500 步。只有宿主实际传入这段时间才会触发，不意味着暂停恢复必然卡顿。

复核正常推进、长帧与暂停恢复时的逻辑步数、剩余时间和封帧耗时。需先确定模拟时间是否允许丢弃、是否允许跨帧补算，再判断是否限制单次推进步数。现有[多 World 时钟测试](../../Assets/Tests/ECSCarrier/BattleRuntimeTests.cs#L119)可作为正常推进对照。

<a id="e04"></a>
### E04 通用快照直接读取战斗组件

[ECSCarrierService.CaptureRow](../../Assets/NexusFramework.ECS/ECSCarrierService.cs#L640) 直接读取 `CAscBasicData.Level`，并写入 [SnapshotRow.BattleLevel](../../Assets/NexusFramework.ECS/CarrierSnapshot.cs#L207)。战斗代码与通用存储在[同一程序集](../../Assets/NexusFramework.ECS/NexusFramework.ECS.asmdef)，Core + ECS 仍可独立安装；问题在于通用投影需要认识业务字段。

后续新增业务状态时，先用现有属性槽或业务侧投影验证能否保持同一发布边界。判断标准是普通 Carrier 不必理解战斗语义，且战斗等级仍与根实体创建、销毁和代次切换同步可见。参见 [R013 库职责](../requirements/R013-ecs-carrier-extension.md#库职责与依赖方向)。

<a id="e05"></a>
### E05 World 扩展只支持单个内部实现

[ICarrierWorldExtension 与 AttachExtension](../../Assets/NexusFramework.ECS/ECSRuntimeService.Extension.cs#L20) 为内部入口，运行时只保存一个 `mExtension`，已有扩展时拒绝再次挂载。当前战斗执行占用该位置，不影响仅用通用 Carrier 服务的模块。

若出现第二个需要独立推进、发布和回收的模块，先用实际业务验证现有批次、属性和引用关系能否满足需求。只有确需共用 World 时，才需明确模块顺序、故障隔离和关闭责任；多扩展接口尚未定案。

<a id="e06"></a>
### E06 公开的 EntityManager 可绕过帧写入边界

[公开契约 IAbilityWorldService](../../Assets/NexusFramework.ECS/Battle/Execution/Ability/Component/AbilityLogic/AbilityLogicFactory.cs#L8) 经 [GASArchitecture 注册](../../Assets/NexusFramework.GAS/GASArchitecture.cs#L34)，由 [BattleRuntime](../../Assets/NexusFramework.ECS/Battle/BattleRuntime.cs#L20) 返回所属 World 的 `EntityManager`。获取入口有运行时检查，但持有该值的调用方可直接改动实体，绕过命令解析、脏标记和 ID 回收。若直接销毁根实体，路由与快照可能仍指向旧实体。

普通业务应使用 Carrier 或 Battle 命令。复核时区分技能逻辑所需的内部访问与普通业务调用，检查直接写入能否导致路由、实体和已发布视图不一致；未发现现有业务实际触发的证据。

<a id="e07"></a>
### E07 同步接口不能区分能力缺失与操作失败

[ECSCarrierService](../../Assets/NexusFramework.ECS/ECSCarrierService.cs#L648) 和 [ECSTagService](../../Assets/NexusFramework.ECS/ECSTagService.cs#L228) 的同步创建、销毁、Trait 或标签写入按契约返回 `0` 或 `false`。跨后端调用方只检查返回值时，无法区分后端不支持与参数错误。`ModifyValue` 在快照模式下返回的是是否受理，也不代表生效。

现有绕行方式见 [G005](../guides/G005-ecs-snapshot.md#frame-contract)：检查 `ReadMode` 与 `ICarrierBatchCapabilities.Supports`，通过批次和逐项回执判断结果。后续只在真实跨后端调用仍无法区分能力时评估接口调整，不把同步写入作为当前 ECS 的预期行为。

## 性能与容量待验证项

<a id="e08"></a>
### E08 单项变化触发整行快照投影

[RuntimeProjection](../../Assets/NexusFramework.ECS/ECSRuntimeService.Frames.cs#L108) 按 Carrier ID 收集变化。[CaptureRow](../../Assets/NexusFramework.ECS/ECSCarrierService.cs#L605) 即使只改标签，也会重新遍历该实体的属性槽，并为配置了 DTO 工厂的 Trait 重建 DTO。[SnapshotTrait](../../Assets/NexusFramework.ECS/CarrierSnapshot.cs#L231) 保存 JSON，完整 Trait 查询时再反射创建并反序列化；直接数值查询不走该读取路径。[分页写时复制](../../Assets/NexusFramework.ECS/PagedSnapshotTable.cs#L74) 能共享未变页，但不能复用被重建行中的所有未变字段。

在相同实体数和变化数量下，对比空帧、仅改标签、仅改数值和混合写入，分别记录投影耗时、DTO 工厂调用次数及托管分配。若考虑复用未变数据，需同时验证旧快照与返回 DTO 的隔离性。

<a id="e09"></a>
### E09 战斗属性访问需要两次线性查找

战斗属性路径先由 [FindInput](../../Assets/NexusFramework.ECS/Battle/BattleAttributes.cs#L156) 按战斗属性集及字段 Code 查找规则输入，再由 [FindSlot](../../Assets/NexusFramework.ECS/ECSCarrierService.cs#L487) 按 `SetId` 和 `SlotId` 扫描根实体的属性缓冲。两次扫描的成本相加，不是相乘。

固定角色数和读写次数，改变单实体属性数量，对比首槽、末槽、缺失字段及持续效果重算成本。若调整定位方式，需覆盖部分字段挂载与 `RemoveAtSwapBack` 后的索引有效性。

<a id="e10"></a>
### E10 批量回收战斗角色重复扫描 World

[SDestroyEffects.ReclaimCarrier](../../Assets/NexusFramework.ECS/Battle/Execution/System/GameplayEffect/Destroy/SDestroyEffects.cs#L49) 每回收一个战斗根，就分别查询技能、效果和 Cue。运行时[关闭流程](../../Assets/NexusFramework.ECS/Battle/BattleRuntime.cs#L199)逐根调用该方法。若每个角色都关联一定数量的实体，批量清理的累计扫描量可能接近平方级。此路径不适用于未启用战斗能力的普通 Carrier。

分别测量单根销毁、同帧批量销毁与整 World 关闭。核对[跨角色来源和待应用效果回收](../../Assets/Tests/ECSCarrier/BattleRuntimeTests.cs#L165)、持续 Cue 终止及 Native 资源释放，不能仅遍历目标身上已生效的效果列表。扫描成本与资源泄漏是不同问题。

<a id="e11"></a>
### E11 大规模 Carrier 的内存和帧耗时缺少本次实测

[ECSRuntimeService](../../Assets/NexusFramework.ECS/ECSRuntimeService.Frames.cs#L35) 限制在所属线程访问；实体和缓冲之外还存在路由字典、快照行、Trait 数据与反向索引。不能只按 ECS 组件大小推算容量，也不能由是否使用 Job 直接判断是否达标。

以物品场景的 50 万全量 Carrier 为验证规模，不视为已承诺容量。区分空根、数值属性、带标签和实际物品字段组合；分别记录创建及首次发布耗时、托管与原生内存峰值和稳态占用。稳定后对比每帧变化 0、100、1 万和 10 万个实体时的执行、投影、发布耗时及 GC 分配，另测标签反查和批量销毁。记录平台、Unity 版本、构建模式与样本分布后再判断瓶颈，不预设并行化或更换存储为解决方案。
