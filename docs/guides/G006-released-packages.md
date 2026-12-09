# G006 已发布包：Core 2.1.x 与 GAS 2.1.0

## 内容清单

最后编辑版本：2.1.2

| 内容 | 状态 | 依据 |
|---|---|---|
| [发布版 Core 接入与功能差异](#released-core) | 正在进行 | 按 `core-v2.1.0` / `core-v2.1.1` 源码与对应包示例核对；未重新安装运行。 |
| [发布版 GAS 接入与玩法入口](#released-gas) | 正在进行 | 按 `gas-v2.1.0` 源码核对；未重新运行发布包。 |
| [从发布版迁移到快照宿主](#move-to-snapshots) | 正在进行 | 发布标签与当前工作区 API 对照；不等于存档迁移验收。 |

**本页主体为 Core 2.1.1／GAS 2.1.0 的旧 API 手册。** 2.1.2 的安装见 [G001](G001-install-and-release.md#install)，升级见[迁移表](#move-to-snapshots)。

## 旧版安装和验证基线

本页适用 **Core 单装 `2.1.1`** 或 **Core `2.1.0` + GAS `2.1.0`**。依照 [G001](G001-install-and-release.md#install) 固定 `manifest.json` 的 Git 标签，提交宿主 `packages-lock.json`。Core 使用 `NexusFramework` 程序集；GAS 再引用 `NexusFramework.GAS`，若直接使用 `Entity` 则也引用 `Unity.Entities`。**不要安装 NF.ECS**，也不要在宿主里调用 `TryBeginFrame` / `EndFrame`。两个发布包组合与当前源码不是同一套 API。

<a id="released-core"></a>

## Core：从启动到保存一个对象

1. 在干净场景挂载 [标签内的 `CoreQuickStart`](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.1/docs/guides/G002-core-quickstart.md#前置条件)。进入 Play Mode 后应看到位置 `(1, 1, 1)` 和 `Tagged: True`；结束时释放架构，重进 Play Mode 不复用旧会话的引用。
2. 在业务架构的 `RegisterComponents()` 保留 `RegisterCoreDefaults()`，登记自己的 Model/Service/Utility。按 [G002 的 Score 示例](G002-core-quickstart.md#通过命令修改用查询读取用事件通知)验证 Command 写入、Query 读取和事件刷新；绑定用 `BindableProperty<T>`，退出时 `UnRegister()`。工厂创建的实例由工厂销毁，手工创建的实例自行初始化和释放。
3. 状态按 Model 与 Carrier/Trait 划分：[G002 托管载体、数值、Tag 和索引](G002-core-quickstart.md#用-carrier-和-trait-管理多实例状态)中的 `HealthTrait`、数值读写、Tag、索引和 [JSON 往返示例](G002-core-quickstart.md#保存与恢复托管载体)可沿用。用新对象 ID 验证 Trait/Tag，还要重建派生索引；独立 Core 推荐 `2.1.1`，它修复了读档过程中句柄复用的问题。不要要求恢复后的数字与保存前一致。

| 发布版要做的事 | 正确入口 |
|---|---|
| 查看 2.1.x 组件注册或替换 ID/Carrier/Tag | 固定契约为 `IIdService`、`ICarrierService` 和 `ITagService`。看[发布装配源码](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.1/Assets/NexusFramework/FrameworkArchitecture.cs)；不要移植工作区的 `IIDModel`、`IMMCUtility` 注册或按前缀授权的装配。 |
| 将稳定键转换为域内运行时 ID | `architecture.GetService<IIdService>().Intern("example.item.definition", "example:item.potion")`；`TryGetId` / `TryGetKey` 查询。在持久层保存键而非数字；普通业务不写保留域。`IdRegistry`、`KeyIndex`、`IdAllocator` 可以独立拥有，不与架构服务共享。 |
| 只计算通用修饰、不改载体 | `CarrierMmc.TryEvaluate(current, modifiers, out var next)`。实际写入仍用 `ICarrierService.ModifyValue`。 |
| 批量创建、挂载、改值、加 Tag、销毁 | 使用 `ICarrierService.Submit` 并逐项检查结果；实时批次非事务。用单项 API 移除 Trait/Tag；不能用工作区的 `ICarrierBatchCapabilities`、来源 Tag、规则、原子多字段或快照回执来编写发布版逻辑。 |
| 在退出前收尾 | 用 `ArchitectureBeforeShutdownEvent` 或由宿主调用；没有工作区的生命周期协调器和异步关闭请求，不在订阅回调中同步拆除通知来源。 |

<a id="released-gas"></a>

## GAS：创建 ASC、施加效果、等待数值变化

1. 采用 [标签内包 README 的 `GasQuickStart`](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/README.md#最小示例)：在 `OnInit()` 注册 Tag、属性集、角色预设、瞬时效果与技能，挂载 `GasQuickStart`，不使用 Luban 也能验收。不要把 `World.DefaultGameObjectInjectionWorld` 当作 GAS 的 World。
2. `CreateGASCarrier(typeKey, ascId[, gameObject])` 同步返回 Carrier ID；`0` 是创建失败。预设缺失又不等于创建失败：角色可能只有 ASC 骨架。用 `GetModel<ConfigModel>().GetAscConfig(ascId)` 查定义，并用 `AttributeService.HasAttribute(actor, set, code)` 检查是否挂了属性。
3. `GetService<EffectService>().ApplyEffect(effectId, target, source)` 受理后由自身 World 的 PlayerLoop / FixedStep 处理。初始 HP `100`，瞬时减 `25` 后应读到 `75`；首读时也要验证初始 Tag。**等待固定帧是冒烟示例，不是请求完成协议。** 正式 UI 用事件或在 Unity 更新中受控地重读状态；不要写死“提交后第 N 个画面帧已生效”。
4. 若验收技能而非直接施加效果，把 ApplyEffect 调用替换为 `gas.GetService<AbilityService>().TryActivate(hero, MyGasArchitecture.HitAbilityCode)`（`gas` 即包示例的 `mArchitecture`）。返回 `true` 只说明找到了可提交的已授予技能，仍需确认实际 HP 或激活事件；`ALApplyEffect` 不自动结束，重放前用 `TryEnd` 并等逻辑处理。

| 玩法需求 | 发布版用法与边界 |
|---|---|
| 动态授予、激活、结束、取消、移除 | `AbilityService.GrantAbility(actor, code, gas)` → `TryActivate` → `TryEnd` / `TryCancel`，用 `IsActive` 看活跃状态；`RemoveAbility` 撤销授予。不要重复授予同一 Code，也不要把活跃状态当作冷却查询。 |
| 配置技能成本、冷却、时间轴和目标 | 在 `ConfigModel` 注册组件配置、`XParamTimeline` 和各 Task；成本与冷却检查不直接扣费或上冷却，仍由 `TaskDoCost` / `TaskDoCooldown` 执行。内置及宿主同程序集的 Logic / Task / Catcher 由 `AbilityService` 扫描、以 `Type.Name` 注册；其他程序集显式绑定相应注册表。参考[标签内的技能测试](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/Tests/ECS/AbilityPipelineTests.cs)和[G003 的组件配置说明](G003-gas-quickstart.md#ability制作和触发技能)，不复制 G003 的帧和请求代码。 |
| 即时、持续、周期、堆叠、MMC | 定义放入 `ConfigModel.RegisterEffect`，通过 `EffectService.ApplyEffect` 施加。配置族与工作区大体同名，参考 [G003 Effect 的概念与配置表](G003-gas-quickstart.md#effect修改数值或维持状态)，字段和支持行为以发布标签内源码为准。默认逻辑步推进 `TimeUnit.Frame`；不要仅因 `TimerService` 有 `NextTurn()` 便假定所有效果阶段都回合制。 |
| 用 UI 查询属性或改基础值 | `AttributeService.GetBaseValue` / `GetCurrentValue` 读不同值，缺项也可能返回 `0`；用 `HasAttribute` 区分。`SetBaseValue` 标记下个固定步重算，`SetCurrentValue` 直接写当前值且不触发重算，不作为常规伤害接口。`SendQuery(new QueryAttributeValue { ... })` 也可读当前值。 |
| 设置角色 Tag 并匹配父级 | 先在安装战斗 Tag 映射前注册 `TagHierarchyData`；使用 `GetService<ITagService>()`。未映射的字符串不能像工作区通用 ECS 那样任意挂载。Tag Code 来自表定义；不要把 Core 域 ID 用于技能条件。 |
| 接表现、动画、声音与目标 | 可在创建时绑定对象，或 `BindGameObjectForCarrier` 后补绑定；表现类型由 `CueService` / `CueHelper` 注册。使用效果 Cue 配置或时间轴 `TaskPlayCue`，先验证对象解析、阶段和资源清理。玩法不要依赖 Cue 执行成功。 |
| 订阅战斗变化 | 订阅 `NexusFramework.GAS.ECS.AttributeChangedEvent` / `AbilityActivatedEvent` 等，而非同名概念的 `GASAttributeChangedEvent` / `GASAbilityActivatedEvent`。事件目标是 `Entity`，用 `GetModel<GASEntityMapModel>().GetCarrierId(entity)` 转换。消费方按自己的对象与会话过滤，并在离场解绑；也可以主动读取属性。 |
| 角色离场、存档和表格 | `DestroyGASCarrier` 不级联销毁独立 Ability/Effect 实体；先停输入、结束/取消并等技能清理，再撤销授予，并让待处理/持续效果结束或由项目验证清理后再销毁。无法安全拆除时由宿主整体结束战斗 World。没有完整 World 存档。用表格时遵循[标签内 Luban 指南](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/docs/guides/G004-luban-workflow.md)，使用发布版 `CreateGASCarrier` 验收。 |

**已知限制：** 发布版桥接和内部运行时包含共享状态，不把多个独立战斗 World 当成已验证的接入方式。默认 JSON 加载器不能解析完整战斗配置，部分 Cue 查询是占位；发布版限制以[标签内 GAS 已知问题](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/docs/issues/IS002-gas.md)为准。

<a id="move-to-snapshots"></a>

## 从旧版迁移到 2.1.2 快照

| 原用法 | 改法与验收信号 |
|---|---|
| 以版本号选程序集；`IIdService` 或 `CarrierMmc` | 改装 G001 中配套的 2.1.2 标签，按 [Core 迁移表](../designs/D015-core-service-composition.md#公开-api-迁移)替换契约，确认独立宿主编译、类型登记和存档键解析。 |
| `CreateGASCarrier` 立即拿 ID | `RegisterType` → `RequestCreateGASCarrier` → 两项创建/启用均成功 → 发布后才读属性；已知载体也可 `RequestEnableGASCarrier`。 |
| 自动 PlayerLoop，等待若干 `FixedUpdate` | 一个宿主驱动 `TryBeginFrame` / `EndFrame(elapsedSeconds)`；下一次成功开帧后观察回执与快照，不校验画面帧数。 |
| `AbilityService`、`EffectService`、`AttributeService` | 改用 [G003 请求和发布读取](G003-gas-quickstart.md#接入自己的工程)；当前值读 `TryGetAttribute`，基础值的玩法调整用瞬时效果，不沿用旧写入接口。 |
| 用 ECS `Entity` 事件通知 UI、自动扫描技能、旧存档或配置生成物 | 改订阅已接线的发布事件并按 Carrier ID 过滤；显式注册 Logic / Task / Catcher，表格走 [G004](G004-luban-workflow.md)重新生成。以稳定业务键恢复状态并重新绑定视图，不迁移旧实体句柄或待执行请求。 |

优先在干净场景验证 HP `100 → 75`、Tag 条件与事件，再测暂停、退出、重进、旧档和项目使用的目标平台。[历史验证记录](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/docs/tests/T005-project-verification.md)只对该记录的范围负责。
