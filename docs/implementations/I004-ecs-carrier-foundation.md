# I004 D016 切片 A–C：独立 ECS Carrier 内核

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [包与生命周期](#包与生命周期) | 已完成 | 未发布工作区：独立包、显式配对和私有 World 已接入。 |
| [根实体与最小 Trait](#根实体与最小-trait) | 已完成 | 未发布工作区：按域发号、根实体存储及延期回收接缝已实现。 |
| [属性、规则与来源 Tag](#属性规则与来源-tag) | 已完成 | 未发布工作区：ECS 权威属性和标签挂载已接入；无公开实例快照。 |
| [切片 C：生产批次与快照](#生产批次与快照) | 已完成 | 未发布工作区：公开实例读写时序、逐项回执与关闭协调已接入。 |
| [GAS 单属性集接入](#gas-单属性集接入) | 已完成 | 未发布工作区：首套属性集的历史验证切片，已被多属性集实现替代。 |
| [GAS 多属性集接入](#gas-多属性集接入) | 已完成 | 未发布工作区：共用属性集目录、数值槽和快照。 |

## 范围

- NF.Core → 架构与消息 → `Architecture`
- NF.Core → Identity 与 Tag → `TagKey`
- NF.ECS → World 与 ECS 执行 → `ECSRuntimeService`
- NF.ECS → ECS Carrier、Trait 与索引 → `ECSCarrierService`
- NF.ECS → 通用属性、规则与 Tag → `ECSTagService`

设计基线：[D016](../designs/D016-ecs-carrier-snapshot.md)；范围为 [R013 的切片 A](../requirements/R013-ecs-carrier-extension.md#交付切片)。

## 包与生命周期

`com.nexusframework.ecs` 和 `NexusFramework.ECS` 单独声明 Core、Entities 及 Entities 代码生成所需的 Collections 依赖，不引用 GAS。包是本地开发预览，宿主的 `Packages/manifest.json` 必须以绝对 `file:` 路径同时显式引用同一工作区的 `Assets/NexusFramework` 和 `Assets/NexusFramework.ECS`。清单中的 Core 版本取自当前包清单，不代表发布标签兼容。

`Architecture` 实现可选的 `IArchitectureLifecycleCoordinator`，未改变 `IArchitecture` 的必需成员。关闭意图先于 `BeforeShutdown` 可见，关闭准备在 `BeforeShutdown` 与 `OnShutdown` 之间运行；启动回滚不执行该准备。`ECSRuntimeService` 在分配前验证宿主能力及精确配对，独占私有 World 的创建和释放；组件生命周期入口须由架构容器调用。Unity 已先回收 World 时，关闭不会重复释放。Carrier 与 Tag 不依赖 Runtime 先初始化，也不各自释放 World。

## 根实体与最小 Trait

`ECSCarrierService` 沿用 D015 的类型域与子域策略，借 `IIDService` 发号；`ID → Entity` 只作路由。根实体保存 ID 与类型，示例 `CarrierPayload` 作为 ECS 组件保存唯一权威值。内部类型与 Trait 反查通过路由读取组件，不另存权威副本。销毁先清实体和路由，再登记待归还 ID；内部回收入口按原域归还，切片 A 不触发生产发布事件。

切片 A 的 `ECSTagService` 只接入 `core.tag` 注册、反向映射和键级层级匹配，复用 `TagKey` 归一化。

## 属性、规则与来源 Tag

切片 B 将数值 Trait 的定义与初值登记为每架构元数据，实例根实体的属性缓冲仅存 `(属性集 ID, 槽 ID, 当前值)`。按 Trait 类型和 `Ordinal` 属性键定位；摘除只清目标属性集。`CopyStoredAttributeSet` 导出脱离 ECS 存储的值映射，留待 C 接到已发布快照。

属性操作绑定所属后端和带代次的实体。规则按命名空间键登记，首版参数为单个 `double`，规则只能按序读取声明输入的前态值。数值阶段先冻结输入，再合并同一槽的直接修改与规则结果；所有槽经 `IMMCUtility` 求值结束后才写回。规则拒绝或抛错只使对应槽的合并项失败，存储故障不按规则失败吞掉。Core 执行保护阻止求值时重入同步生命周期操作；ECS 同时拒绝求值期的内部写入和元数据变更。显式延迟关闭请求不在本切片。

Tag 缓冲按标签与挂载种类区分固定和临时，临时来源是业务提供的 `Guid`，全零值也可用于临时来源。移除只影响指定挂载；最后一条移除后释放缓冲，实体销毁时自动清理。内部精确、层级与组合反查基于去重后的有效标签；纯 `None` 从全部存活实例筛选，不维护历史挂载索引。当前反查扫描权威 ECS，公开查询仍不读取它。

## NF 组件代码索引

### 架构与消息

- [Framework.cs](../../Assets/NexusFramework/Framework.cs) · `IArchitectureLifecycleCoordinator`：供独立程序集使用的最小关闭接缝。
- [FrameworkArchitecture.cs](../../Assets/NexusFramework/FrameworkArchitecture.cs) · `Architecture.Shutdown`：维护关闭意图和准备动作顺序。

### Identity 与 Tag

- [ITagService.cs](../../Assets/NexusFramework/API/ITagService.cs) · `TagKey.TryNormalize`：向独立后端开放同一非抛出规范入口。
- [ECSTagService.cs](../../Assets/NexusFramework.ECS/ECSTagService.cs) · `InternTag`：登记规范化键与祖先键。

### World、Carrier 与 Trait

- [ECSRuntimeService.cs](../../Assets/NexusFramework.ECS/ECSRuntimeService.cs) · `ValidateComposition`、`ReleaseRetiredIds`：校验配对、持有 World，并管理延期归还。
- [ECSCarrierService.cs](../../Assets/NexusFramework.ECS/ECSCarrierService.cs) · `CreateStoredCarrier`、`AttachStoredPayload`、`DestroyStoredCarrier`：操作 ECS 权威存储，不走 Base 后端。
- [BattleRuntime.Configuration.cs](../../Assets/NexusFramework.ECS/Battle/BattleRuntime.Configuration.cs) · `RegisterAttributeSet`：将战斗 Code 对应到通用属性集定义；`TryGetAttribute` 读通用属性快照。
- [BattleAttributes.cs](../../Assets/NexusFramework.ECS/Battle/BattleAttributes.cs) · `TryRead`、`TryWrite`：将战斗规则输入与通用槽的当前值结合，在当前逻辑步内读写。

## 生产批次与快照

[Core 批次契约](../../Assets/NexusFramework/API/ICarrierService.cs)（`CarrierOperation`、`CarrierBatchReceipt`）为 ECS 提供只读回执和后端完成端。`BaseCarrierService.Submit` 在原有五阶段同步执行前整批拒绝不支持的操作。ECS 创建前须登记类型；批次中的 Trait 首版仅支持具有 DTO 工厂的数值 Trait，挂载使用登记初值，非空创建描述明确失败。DTO 工厂在投影时运行，结果以值和 JSON 冻结，读取用无参构造和 `FromJson` 还原脱离存储的副本。

[帧入口](../../Assets/NexusFramework.ECS/ECSRuntimeService.Frames.cs)（`TryBeginFrame`、`EndFrame`）连接采集、候选与发布。[批次执行](../../Assets/NexusFramework.ECS/ECSRuntimeService.Execution.cs)区分校验失败、合并冲突和同帧抵消，入队按已发布实体代次绑定裸 ID；按帧分组收集，发布后才完成回执。`CarrierSnapshot` 用稀疏分页行与反查桶更新实例视图；Tag 反查按有效键及祖先去重。回执先于净事件派发，通知结束后归还销毁 ID。

[原子属性提交](../../Assets/NexusFramework.ECS/ECSCarrierService.Atomic.cs)（`ApplyAtomicStoredValues`）先校验并记录每个槽的前值；写入故障时逆序恢复已尝试的槽。运行时保留旧发布根，停止权威访问和继续推进，未发布批次得到故障或取消终态。[Core 生命周期](../../Assets/NexusFramework/FrameworkArchitecture.cs)（`RequestShutdown`、`ProtectNotification`）与[工厂关闭](../../Assets/NexusFramework/ArchitectureFactory.cs)（`RequestDestroyArchitecture`）共享延迟清理；失败的工厂实例继续保留登记与 ID。

## ECS 与 GAS 关键回归夹具

- [ECSFrameTests](../../Assets/Tests/ECSCarrier/ECSFrameTests.cs) 使用真实宿主的 `ICarrierService` 和 `ITagService`，补入 Trait 摘除、最后一个来源 Tag 移除和跨实体规则的公开批次场景。读视图分别保留操作前、封口后与下次开帧后的结果；类型、Trait 与 Tag 反查共享发布边界。
- [TimelinePipelineTests](../../Assets/Tests/ECS/TimelinePipelineTests.cs) 配置父级必需标签与激活拥有标签，并使用 [ProbeAbilityTask](../../Assets/Tests/Infrastructure/ProbeAbilityTask.cs) 记录任务销毁；[EffectPipelineTests](../../Assets/Tests/ECS/EffectPipelineTests.cs) 增加按逻辑帧与回合运行的持续效果，订阅实际系统派发的属性变化与效果移除事件，并区分到期标记与后续清理。夹具通过正常的技能移除和载体销毁入口释放新增场景的原生数组。未修改 ECS 或 GAS 运行时代码。

## 切片 D：迁移前置

[NF.ECS 扩展接缝](../../Assets/NexusFramework.ECS/ECSRuntimeService.Extension.cs)复用生产帧队列、代次绑定与回执，可在同帧创建后附加状态，也可在销毁既有根前回收附属状态。扩展初始化失败时，先清理扩展再释放 World。该接缝仅在 NF.ECS 内部暴露 World，尚未接到真实 GAS 装配。

旧 GAS 路径中，[事件桥](../../Assets/NexusFramework.ECS/Battle/Events/GASInternalBridge.cs)按 World 存储和派发；[技能逻辑工厂](../../Assets/NexusFramework.ECS/Battle/Execution/Ability/Component/AbilityLogic/AbilityLogicFactory.cs)从目标 World 解析架构，配置写入显式接收目标 manager。冷却和周期效果按原型配置重新创建实例，避免浅克隆共享原生资源。[销毁系统](../../Assets/NexusFramework.ECS/Battle/Execution/System/GameplayEffect/Destroy/SDestroyEffects.cs)提供旧 `DestroyGASCarrier` 的级联清理，按来源、目标和技能追踪活跃效果及尚未执行的请求。

## 切片 D：生产切换中的编译修正

`BattleRuntime.Execution.Publish` 在快照发布的保护作用域内交付战斗通知；已接通属性当前值变化和技能激活事件，通知捕获时将实体解析成 Carrier ID。[执行事件](../../Assets/NexusFramework.ECS/Battle/Events/GASExecutionEvents.cs)与[公开事件](../../Assets/NexusFramework.ECS/Battle/Events/GASEvents.cs)分文件存放，保留原 GUID。`CueLog` 不再引用 ECS 实体，仅记录来源类型和消息。

## 切片 E：生产 GAS 回归夹具

[ProductionGASRegressionTests](../../Assets/Tests/Runtime/ProductionGASRegressionTests.cs) 使用派生自生产 `GASArchitecture` 的最小宿主，注册 ASC、技能、属性集、标签和时间轴配置，通过公开入口创建角色、提交技能请求并推进固定步。即时扣费场景使用两个独立技能，避免同一技能的激活标记合并，并分别配置足以支付一次和两次的法力；时间轴场景使用现有扣费、冷却和施加效果任务。夹具分别记录批次回执、激活通知、属性变化和回调内的公开快照读值，不改动运行时。

### 施法判定修正

[激活系统](../../Assets/NexusFramework.ECS/Battle/Execution/System/Ability/STryActivateAbility.cs)退出 ECS 查询后逐项判定并执行，后一请求可见前一激活逻辑已写入的费用。费用检查对标脏属性使用与属性重算相同的计算，不提前改写快照或派发当前值通知。时间轴任务和效果管线仍在原阶段触发。

冷却检查按当前 World 的 `BattleTags` 读取权威标签；效果激活与失活分别在 ECS 查询结束后按效果来源挂载和清除标签，不为生产角色添加旧缓冲。[回归夹具](../../Assets/Tests/Runtime/ProductionGASRegressionTests.cs)增加冷却到期后重试，以及两个效果共享同一标签时的独立失活场景。

## GAS 单属性集接入

[配置装配](../../Assets/NexusFramework.ECS/Battle/BattleRuntime.Configuration.cs)在每个架构首次执行有属性集的配置装配时，将第一套定义登记为数值 Trait。相同集编号且字段集合一致的后续挂载复用登记；各实例在挂载时提供自己的初值。字段不匹配、其他集及未命中登记的运行期挂载仍沿用原战斗槽，此切片未改配置格式或引入公开接口。

[战斗属性接入](../../Assets/NexusFramework.ECS/Battle/BattleAttributes.cs)通过 `ECSCarrierService` 的登记、槽绑定和写入使用通用当前值；基础值、边界与重算标记仍由 GAS 持有。战斗阶段更新当前值后，沿用现有帧变更收集标记载体；已迁移属性只进入通用 Trait 快照，不再进入战斗专用数值字典。普通批次不能挂载、摘除或将这套 Trait 作为数值操作的读写目标，以免绕过战斗规则。

## GAS 多属性集接入

属性集目录同时接受原有的 Trait 类型和命名空间键：两种入口使用同一套 `SetId`、字段槽和当前值缓冲。`AttachStoredAttributeSets` 先验证整组定义、重复挂载及初值，再写槽。未提供覆盖时挂全套；显式字段映射只挂其中的字段。`CaptureRow` 按实例实际存在的槽生成读视图，不再扫描全目录或调用战斗属性捕获。

`GASArchitecture.OnInitialized` 从配置模型登记并冻结完整属性集。ASC 按配置 ID 引用，战斗按 `AttrSetCode` 定位；同一 Code 不得对应多个定义，旧整数 Code 在接入层映射为 `gas:attribute-set/<code>`。Luban 表和公开 GAS 查询的数字参数不变。配置创建、启用和运行期追加复用 `BattleAttributes.Attach`。战斗规则输入保留基础值、边界、重算标记及对应槽位；同一逻辑步直接读写通用槽，并沿用帧变更收集。缺少必需费用槽时拒绝激活；运行期挂载的字段会把已生效的持续效果计入首次发布的当前值。删除单集试验用的 `RegisteredTrait`、预留的负数槽和战斗属性专用快照。命名属性集未加入按 Trait 类型提交的公开批次，因此 GAS 继续控制战斗写入；旧夹具的 `BEAttrSet` 不在本轮迁移范围。

Demo 在装配时登记一套 `HP / MP / Attack` 定义，再使用已有运行期请求为玩家和敌人分别挂载自己的字段与初值。敌人未挂接的字段不会自动补零。

### 改动文件与类型职责

以已完成的**单属性集切片**为基线：本切片修改 **12 个既有 C# 文件**（NF.ECS 7、NF.GAS 2、Demo 1、测试 2），没有新增或删除生产、测试源码文件；另更新实现、验收和使用指南共 4 份。此处只统计本切片最终留下的改动，不含既有工作区变更、Unity 元文件或临时验证脚本。表中类型包括本次修改的类型及理解该改动所需的同文件类型，并非全部声明。

| 文件 | 类型与职责 | 与其他文件的关系 |
|---|---|---|
| [ECSCarrierService.cs](../../Assets/NexusFramework.ECS/ECSCarrierService.cs) | `ECSCarrierService` 管理属性集目录和实例存储；`AttributeSetDefinition` 保存字段键、槽编号和默认值；`AttributeSlot` 保存实例当前值；`BoundAttribute` 把槽绑定到服务与实体。 | `BattleRuntime` 登记定义，`BattleAttributes` 挂载并读写槽；`CaptureRow` 将实际存在的槽投影到 `SnapshotRow`。 |
| [CarrierSnapshot.cs](../../Assets/NexusFramework.ECS/CarrierSnapshot.cs) | `CarrierSnapshot` 持有发布视图；`SnapshotRow` 保存单个载体已经发布的按键属性；`SnapshotTrait` 保留原有类型化 Trait 的投影。 | `ECSCarrierService` 生成行，帧运行时发布；GAS 查询经 `ECSCarrierService` 读这一行，不读执行中的 World。 |
| [ECSRuntimeService.Execution.cs](../../Assets/NexusFramework.ECS/ECSRuntimeService.Execution.cs) | `ECSRuntimeService` 的批次执行部分；普通属性操作仍按 Trait 类型绑定。 | 分离通用批次与扩展命令，后者交给 `BattleRuntime.Execution`。成功项进入待投影载体集合。 |
| [BattleRuntime.Configuration.cs](../../Assets/NexusFramework.ECS/Battle/BattleRuntime.Configuration.cs) | `BattleAttributeDefinition` 描述单字段初值和边界，`BattleAttributeSet` 组织一套字段，`BattleActorDefinition` 组合多套定义；`BattleRuntime.Execution` 维护 Code 到定义的映射；`AttributesCommand` 携带运行期追加请求。 | 接收 `GASArchitecture` 的配置或请求；用共用目录校验字段，创建、启用和追加最终都调用 `BattleAttributes.Attach`。 |
| [BattleRuntime.cs](../../Assets/NexusFramework.ECS/Battle/BattleRuntime.cs) | `BattleRuntime` 持有执行实例；`EnableCommand` 传递角色定义；同一个 `Execution` 分部类分派命令、推进固定步、汇总快照变更。 | 接入 `ECSRuntimeService` 的扩展阶段；命令分派调用配置分部或 `BattleAttributes`，固定步结束收集属性变更。 |
| [BattleAttributes.cs](../../Assets/NexusFramework.ECS/Battle/BattleAttributes.cs) | `BattleAttributes` 桥接通用属性存储；`RuleInput` 保存基础值、上下限、重算标记和对应槽号；`SnapshotChanged` 标记当前值变化。 | 经 `ECSCarrierService` 挂载、读写权威槽；通过既有 `AttributeHelper` 计算持续效果；不持有第二份当前值。 |
| [STryActivateAbility.cs](../../Assets/NexusFramework.ECS/Battle/Execution/System/Ability/STryActivateAbility.cs) | `STryActivateAbility` 逐项检查激活条件；`AbilityActivationResult` 区分费用不足等失败原因。 | 费用检查经 `AttributeHelper` 读战斗执行态；生产角色缺少必需费用槽时返回 `FailCost`，不读取公开快照。 |
| [GASArchitecture.cs](../../Assets/NexusFramework.GAS/GASArchitecture.cs) | `GASArchitecture` 冻结配置 ID 到属性集定义的映射，提供创建、启用、挂载和查询入口。 | 从 `ConfigModel` 收集定义，经 `BattleRuntime` 登记 `AttrSetCode`；不在架构中缓存角色的当前值。 |
| [ConfigModel.cs](../../Assets/NexusFramework.GAS/Models/ConfigModel.cs) | `ConfigModel` 保存配置原始定义，本次增加供初始化使用的定义枚举。 | 供 `GASArchitecture.OnInitialized` 建目录；不持有 ECS 槽或快照。 |
| [DemoGameArchitecture.cs](../../Assets/Demo/Architecture/DemoGameArchitecture.cs) | `DemoConfigLoader` 声明完整属性集；`DemoGameArchitecture` 在装配时调用它。 | 已有 `DemoSceneManager` 只选角色要挂的字段、提交实例初值，不负责定义字段全集。 |
| [ECSFrameTests.cs](../../Assets/Tests/ECSCarrier/ECSFrameTests.cs) | `ECSFrameTests`、测试 `Host`、`ValueTrait` 和 `FlagTrait` 组成通用 Carrier 测试夹具。 | 挂接 `ECSRuntimeService`、`ECSCarrierService` 和 `ECSTagService`；按键属性的回归入口为 `KeyedSetsRejectPartialGroupsAndPublishOnlyMountedFields`。 |
| [ProductionGASRegressionTests.cs](../../Assets/Tests/Runtime/ProductionGASRegressionTests.cs) | `ProductionGASRegressionTests` 通过派生自 `GASArchitecture` 的 `Host` 构造实际配置；`ImmediateCostLogic` 接入即时扣费。 | 走生产创建和施法路径，并对照 GAS 查询与通用快照查询；验收证据单独记录在 [T007](../tests/T007-ecs-carrier-foundation.md#gas-多属性集接入验收)。 |

### 调用链与状态归属

1. **定义装配**：`ConfigModel` 的配置 ID 供 ASC 引用 → `GASArchitecture.OnInitialized` 冻结角色配置所用的属性定义 → `BattleRuntime.Execution` 将战斗用的 `AttrSetCode` 映射到通用定义 → `ECSCarrierService` 分配架构内 `SetId` 与集内 `SlotId`。这三种标识不可互换。
2. **实例挂载**：`GASArchitecture` 提交创建、启用或追加命令 → `ECSRuntimeService` 在帧内解析目标 → `BattleRuntime.Execution` 调用 `BattleAttributes.Attach` → `ECSCarrierService.AttachStoredAttributeSets` 先校验整组，再将当前值写入根实体的 `AttributeSlot` 缓冲，GAS 在同一根上挂规则输入。子集没有的字段不会分配槽，重复挂载不会改写旧槽。整组校验不等于技能装配异常时的整角色回滚，后者仍走现有帧故障处理。
3. **同一逻辑步读写**：`STryActivateAbility.CheckCost` / 效果逻辑 → [AttributeHelper.cs](../../Assets/NexusFramework.ECS/Battle/Attributes/AttributeSet/Component/AttributeHelper.cs) → `BattleAttributes`。基础值和重算状态由 `RuleInput` 持有，重算结果写入对应的通用槽。后一个战斗判定能读到前一个已生效的变化，普通批次仍不能写入这些战斗槽。
4. **对外发布**：`BattleAttributes.CollectChanged` 把值变动加入帧的变更集合 → [ECSRuntimeService.Frames.cs](../../Assets/NexusFramework.ECS/ECSRuntimeService.Frames.cs) 在 `EndFrame` 调用 `CaptureRow` 生成候选行 → 下一次 `TryBeginFrame` 切换发布视图后完成回执和派发通知。`TryGetAttribute` 与 `TryGetAttributeValue` 都读同一份已发布数据。

后续排查可按症状定位：配置 ID 或 Code 不匹配先看 `GASArchitecture`；挂载失败或字段缺失先看 `BattleAttributes.Attach` 与目录；同 tick 数值不对先看 `AttributeHelper` 和规则输入；执行值正确但外部没更新，检查变更收集和帧投影。

## 边界与遗留

旧同步 ECS 实例写仍拒绝；`ModifyValue` 只表示受理，需追踪结果时使用 `Submit`。生产 `GASArchitecture` 已切到 NF.ECS 装配，旧同步宿主仅用于测试；生产战斗标签、完整事件语义、独立宿主与 Demo 仍需联验。外部可变索引、ECS 读档、正式发布兼容性和负载预算不在已交付范围。
