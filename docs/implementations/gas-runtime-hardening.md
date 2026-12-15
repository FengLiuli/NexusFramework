# GAS 2.2.0 运行时加固记录（P0–P3）

职责边界：GAS 负责配置、装配和表现，ECS/Battle 执行；Carrier 持有 ECS 状态，查询沿用逐帧发布的快照。

**最终复验（2026-12-14）：P0–P3 范围内的 Unity 筛选用例 361/361 通过，0 失败、跳过或不确定。** 测试完成后 Editor 滞留，外层 runner 返回 124。下文按实施顺序保留各阶段的交接和待测状态；最终结果与范围以[独立验收记录](../tests/gas-runtime-hardening.md)和文末复验结论为准。

## P0：标签与 World 关闭

已实施。前置记录：旧宿主与 Config 的接入见 [R013 D/E](ecs-gas-de-production-host.md) 和 [IS002 官方表格](gas-config-onboarding-official.md)；本批仅记录语义修补，不重复搭建步骤。

- `JsonConfigLoader.ParseAbility`：从一条 JSON 行构造技能配置（非法行返回 `null`）。`ActivationBlockedTags` 是任一命中即拒绝，所以映射到要求结构的 `none`；必需标签仍映射到 `all`。变更仅影响 JSON 该字段，不重释已明确配置的 `all/any/none`。
- `STryActivateAbility`：生产 World 的标签比较以 `BattleTags.Context.Matches` 为准；无上下文的旧 World 保留旧标签表。阻挡采用其他活跃技能声明的标签作为条件，取消采用当前激活技能声明的标签作为条件，匹配目标均为候选技能的资产标签；不改变取消标记或活跃状态的所有权。
- `BattleRuntime.Execution.Shutdown`：回收 World 时持续 Cue 的移除回调必须先看到原表现绑定，之后统一清理 World 所属 `_presentation`。不改 `BeforeRootDestroyed` 的单 Carrier 顺序。

### 实现细节与交接

- `STryActivateAbility.OnUpdate`：把一次获取的所属 World 标签上下文传入取消检查；仍是先消费请求，再加活跃状态、播放取消命令、发事件，不改变队列顺序。
- `CheckGameplayTagsValidToActivate`：在剩余条件不变的前提下，将其他活跃技能的阻挡数组传给 `AbilityHasAnyTags`，任一命中即拒绝本轮激活。
- `AbilityHasAnyTags`：以候选技能的资产标签为实际值，以阻挡/取消列表为查询；无资产或未匹配返回 `false`。没有生产上下文才读旧 `SingletonGameplayTagMap`（不是未知代码时回退）。
- `CancelAbilitiesWithTags`：不取消自己，只给同所有者、活跃且未排队取消的匹配技能添加 `CAbilityInTryCancel`，由后续系统执行。
- `Shutdown`：有效 World 上按快照枚举 ASC 根回收，内部 `finally` 维持旧标签表销毁；外部 `finally` 即使回调抛异常、World 已失效也解除对象绑定和 `GASEntityRef` 引用。单根仍是回收再解绑。

待测试：JSON 空阻挡、单/多阻挡以及父子方向；生产同帧阻挡和取消（包括旧 World 回退）；关闭回调可解析表现对象，关闭后不再保留绑定；单 Carrier 保持同样行为。已交接；独立验证待回传。

## P1.1：ASC 引用与零值兼容

开始实施。四种数据入口最终共用 `GASArchitecture` → `BattleRuntime` 的建角/启用路径，引用校验放在消费点，而不是分别在各 Loader 复制。NF.Config 的源表诊断仍保留。

- `GASArchitecture.DescribeAsc`：输入 ASC 配置号，成功返回角色定义，未知非零、引用缺失返回 `null`。注册过的 `0` 优先：Emberheart 的表格回归确实以 `0` 取得非空默认 ASC；只有未注册的 `0` 产生无属性/标签/技能的一级根。不重新解释其他领域已有的合法零值。
- `RequestCreateGASCarrier` / `RequestEnableGASCarrier`：共享上述解析，未知定义通过 Battle 拒绝入口而非排队；未创建根或写战斗组件。引用存在而运行时目标发生冲突的情况仍由命令回执报告。
- `BattleRuntime.CanEnable`：所有 Actor 来源统一检查所引用的属性集与安装的标签代码；没有标签时通过，不读取后续可变配置的 Tag 表。场景指定 `0` 的验证须同时覆盖配置存在和不存在两种情况。
- `BattleRuntime.Execution` 构造函数复制传入的标签字典；`HasTagCode` 只读此宿主的安装快照，不因调用方事后新增/删改代码而改变判定。Emberheart 的 `exgas_tbasc.json` 中 0 号角色等级 3，引用 Tag 200、属性集 2、技能 1001–1006；未注册时仍允许省略 `ascId`。代码已交接，独立验证待回传。

## P1.2：逻辑装配与失败边界

开始实施。由建角、单独授予、效果授予共享装配逻辑，避免一个入口完成校验后另一个入口仍留下残缺实体。

- `MCConfAbilityLogic.CanLoad`：以声明、解析类型、配置提供者为输入；拒绝空参数、未知/抽象/开放泛型/非技能类型、无受支持公开构造、注册参数或泛型参数不匹配、无有效时间轴。允许只用 `Register` 注册的闭合泛型技能；非泛型移动技能的配置参数与激活期输入不是一回事。
- `TryLoad` 在技能实体已有最终 Owner/Code 后构造并注入参数；构造和参数回调异常仅令此次装配失败，不将空逻辑写入 ECS。`LoadToGameplayAbilityEntity` 兼容直接调用，不能装配则报告异常，不再只打一条日志后继续。
- `BattleRuntime.GrantAbility`、`CanEnable` 在提交前检查声明；可预见的无效配置 `Rejected`。`TryBuildAbility` 先构造不在 `BAbility` 的临时实体，成功后调用方才转移所有权，失败回收 NativeArray、费用/冷却原型与临时实体。`Execution.ExecuteAbility` 对运行时构造失败返回 `ValidationFailed`；若无逻辑声明仍允许纯数据技能。
- `Execution.EnableActor` 先构造整组技能再挂属性与战斗状态，失败销毁已构造但未链接的技能。不会回滚前面已单独成功的 `CreateCarrier` 操作。`SAddGrantedAbility.OnUpdate` 复用相同装配，失败不写授权槽、不发起激活。`STryActivateAbility.CanActivateAbility` 对显式存在但失效的 `MCAbilityLogic` 在产生任何激活副作用前返回 `FailOtherReason`。
- `Execution.CanGrant`：输入组件序列，检查空项、重复组件与逻辑声明。`MCConfAbilityLogic.Accepts` 按实际泛型约束校验输入，时间轴必须有正 ID 且能取得有效时长的定义；`ExecuteAbility` 对不匹配的激活输入或抛错的自定义 `SetParam` 返回 `ValidationFailed`，不投递本次激活标记。自定义逻辑构造和 `SetParam` 应无外部副作用，框架不会还原项目回调对外部状态的写入。
- `BattleRuntime.DiscardAbility`：只清理未链接实体持有的原生资源和原型，不触发技能取消；`GEConfigHelper.CreateFromRecipe` 在配方加载抛错时释放尚未移交的效果原型后原样抛出，不将未知的 ECS 写入错误伪装成普通校验结果。

待测试：未注册、声明类型不符、错误构造签名、构造/参数回调抛错、参数错配、时间轴引用缺失；初始技能、独立授予、效果授予和数据型技能；费用/冷却原型回收，异常后不链接、不活跃、无成功事件。已交接，独立验证待回传。

## P1.3：战斗配置的所有权

开始实施。读取现有路径发现：仅克隆外层数组不会隔离费用、冷却、叠层溢出、效果授予、Cue/MMC 参数与时间轴片段；`TaskApplyEffects` 还会在触发帧取 GE，不能只复制时间轴。复制和绑定都在定义交付时做，不在逐帧快照发布时重建。

- `BattleDefinitionCopy.Ability` / `Effect`：分别接收技能组件序列和效果数组，输出调用方持有的独立副本，保留空项供校验拒绝。内嵌技能、原型数组、修饰器及其 MMC、Cue 与标签数组递归复制；纯值与类型元数据不复制对象。框架类之外的自定义组件仍要求只携带数据。
- `Parameter`：复制 `XParam` 的实际子类，包括自动属性背后的可变字段、数组、列表和嵌套参数；`Timeline` 复制全部轨道、片段和各自参数。调用方不能通过共享参数对象改变已排队或正在运行的实例。
- 实现细节：`CopyData` 只遍历战斗配置、参数和时间轴的数据字段，类型、字符串、数值及 Unity 资源引用保留身份；不使用编辑器专用的 Excel 编解码，避免 Player 无实现、可选值丢失或私有 setter 丢失。深度上限用于拒绝无穷递归或异常复杂的定义，不允许在失败时退回共享可变引用。

### ConfigModel 与提交边界

- `GASArchitecture.OnInitialized`：标签与属性目录一次性转交 ECS，成功后 `ConfigModel.SealStartupDefinitions` 锁定定义。`IsProduction` 区分由 GASArchitecture 管理的生产配置和脱离宿主的旧工具缓存；`OnDeinit` 清空缓存并解除安装标记。旧工具仍可读取自己的原有引用；正式运行时不能通过 Getter 修改定义。
- `RegisterEffect` / `GetGameplayEffectConfig` 按配置号写入/读取独立 GE 图；`RegisterAbility` / `GetAbilityConfig` 同理处理技能图；`RegisterTimelineAbility` / `GetTimelineAbilityParam` 隔离每个任务的参数。允许替换，缺号仍返回 `null`。生产入口写入前完成复制，复制失败不会先覆盖缓存。
- `RegisterCues` / `GetGameplayCueConfig` 经 `CopyCue` 复制参数和过滤标签；`RegisterMmcs` / `GetMmcConfig` 经 `CopyMmc` 复制参数，空数组按无条目处理，越界查询返回默认值。`RegisterAscConfig` / `GetAscConfig` 经 `CopyAsc` 隔离属性、标签与技能引用数组。
- `RegisterTagHierarchy` / `GetTagHierarchy` 经 `CopyHierarchy` 复制节点与子节点；`RegisterAttrSetDef` / `GetAttrSetDef` 经 `CopySet` 复制属性数组。安装后调用上述两个写入入口抛 `InvalidOperationException`，不使模型与 World 的编译目录产生分歧。
- `BattleActorDefinition` 构造时复制技能、标签与集合，保留缺失配置给 `IsValid` 拒绝。`GrantAbility` 复制预检的对象；`ActivateAbility` 冻结输入参数。`ApplyEffect` / `EffectCommand` 持有本次提交的独立配方。上述所有权只覆盖数据，不接管 GameObject 或其他资源的生命周期。复制边界已交接，独立验证待回传。

### P1.3b：统一预检与延迟引用

- `BattleRuntime.Execution.CanGrant` / `CanApply`：同一套规则用于 C#、JSON、Luban 和可选 NF.Config 的最终组件，分别接收技能/效果的私有副本。拒绝重复组件、空配方、未知标签、无效持续/周期、非法修饰器和无法装配的嵌套授权；`Known` 按 World 标签代码表校验可选数组。`ValidModifier` 检查已注册属性地址、枚举、有限值、除零、MMC 类型与参数，区分注册过的地址和目标当前是否挂载，后者仍由执行逻辑处理。
- `ValidCue` 检查 Cue 类、参数和所有过滤条件；`ValidPair` 只验证类型与泛型参数，不执行项目构造函数。`BindReferences` 由技能声明捕获所引用的时间轴、效果和任务参数；`CaptureEffects` 递归预检直接效果及 `TaskApplyEffects` 引用，限定递归深度，缺失则拒绝整个请求。
- `BoundAbilityDefinitions.GetTimelineAbilityParam` / `GetGameplayEffectConfig` 只提供授予时捕获的依赖；`AbilityLogicBase.ConfigProvider` 优先读这份私有目录，未绑定的旧 World 才读原提供者。仅捕获内建声明引用，不复制宿主整个缓存或推断任意业务代码的依赖。`MCConfAbilityLogic.TryLoad` 在 `SetParam` 前转交该快照。`BattleActorDefinition.ForSubmission` 为每次提交另取副本，允许调用者复用同一个角色模板。`CreateConfigured` / `EnableConfigured` 在调用 `CanEnable` 前使用该副本，预检失败不进入执行队列。
- `MCConfModifiers.LoadToGameplayEffectEntity` 允许直接 C# 省略可选 MMC，等价于空 `MMCConfig`。不改变有效 MMC 的实例化逻辑。

待测试：四入口同一缺失引用/无效组件的拒绝、未挂载槽与未注册地址的区别、配置写入/读出和排队前后深层修改、已授予时间轴触发前替换效果、显式重新授予读取新配置、启动目录安装后的覆盖拒绝。已交接，独立验证待回传。

兼容修正：Emberheart `DemoCostMPConfig` 是已有的费用装配组件，直接写 `MCModifiers`。`CanGrant` 不依赖具体配置类名，`TryBuildAbility` 在费用原型实际形成后检查 `MCModifiers`，不存在才拒绝并清理。此处修正新预检对旧扩展的误限，不增加 P3 接口。

## P2.1：宿主拥有的配对目录

开始实施。运行时只要有宿主目录，缺键就视为不可解析，不在各宿主间或静态表里猜一个实现。

- `BattleTypeRegistry`：一个宿主一份，`Cues` 直接复用 `CueHelper.Registry`，其余分类各持有 `Pairs`。`Pairs` 构造时记录允许的逻辑基类；`Register` 接收键、具体逻辑和参数类型，完整配对才写，重复相同值幂等，同键异值抛 `InvalidOperationException` 且不覆盖。`GetLogicType` / `GetParamType` 从同一条记录按精确键取得类型，缺失返回空。`Close` / `Dispose` 清空本目录且拒绝再次写入，不触碰其他宿主。
- `CueService.Types` 负责目录生命周期，`CueTypes` 仍是原 Cue 注册入口。`OnInit` 初始化并扫描，失败调用 `OnDeinit` 释放本宿主；`ScanAndRegisterAll` 扫描 ECS、GAS 与宿主程序集，按闭合泛型推断配对，支持短名与全名。`GASArchitecture.BattleTypes` 提供当前宿主目录；默认 `CreateConfigLoader` 使用它，`RegisterComponents` 注册同一服务，`OnInitialized` 将其交给战斗执行器。
- `CueService.RegisterCategory`（扫描内部函数）按类别分组，短名冲突时只登记全名；`InferParamType` 沿泛型基类链取实际参数，非泛型实现需要显式配对；`RegisterCueType` 两个重载仍转给 `CueTypes`，保留显式别名与旧查询的歧义处理。`ValidModifier` 仍将无参数 `MMCNone` 视为固定量。

### P2.2：运行时只查所属 World

- `BattleRuntime.Install` / `Execution` 构造 / `Initialize`：原签名供旧宿主使用，新增重载向 `AbilityLogicFactory.BindWorld` 交付宿主目录。`WorldContext` 仅引用目录，不负责关闭；`AbilityLogicBase` 经绑定上下文取 `Types`，生命周期仍跟随 World。
- `MCConfAbilityLogic` 使用 `ResolveType`、`CanLoad` 与 `TryLoad` 在预检和构造时读取同一配对；无参兼容加载器可通过 `FromLegacy` 在解析当下显式捕获旧实现和参数，不在生产执行时读取静态注册。`AbilityLogicFactory.TryCreateAbilityLogic` 使用上下文所属目录，`CreateAbilityLogic` 从已确定类型按架构构造优先、EntityManager 次之实例化；`TryCreateAbilityTask` 从技能的 World 决定实现并阻止未解析任务被静默跳过。
- `Execution.BindReferences` / `ValidClip`：时间轴上的任务签名、参数、嵌套目标捕获器与 Cue 在授予前解析，缺键、错参数或无法构造返回 `false`；`CatchSelf` 等无参捕获器兼容省略 `XParamNone`。`TaskApplyEffects.InitParameters` 通过技能获取目录，`TargetCatcherHelper.TryCreateTargetCatcher` 只在无宿主时使用原映射；`TaskPlayCue.OnBegin` 与 `XParamCue.GetCueConfig` 读取本宿主 Cue。`GasTableConfiguration.InstallCombat` 依赖宿主已扫描的内建时间轴、任务与捕获器全名，不再污染静态表。

### P2.3：JSON 与 Luban 的宿主配对

- `JsonConfigLoader` 两个构造入口区分旧工具和指定目录的生产加载器。`ParseAbility` 取同键逻辑与参数；`ParseGameplayCue` / `ParseMmc` 解析及校验本地配对，`ParseGameplayEffect` / `Modifier` 构造内联对象时仍从同一目录取类型。缺键沿用空返回，不查别的宿主或 CLR 名称。
- `XParamFiller.Fill`、`FillLogicParam` 兼容无目录调用，新增带目录重载传给 `FillMembers`。`FillPolymorphic` 对内嵌 Cue/Catcher 依所属目录反查参数，并将目录传给递归填充。旧静态反射解析仅在没有目录时使用；类型或字段不匹配则返回失败，不交付半个参数。
- `LubanConfigLoaderGenerator.WriteClass` 输出两个加载器构造入口；`WriteAbilityConfigMethod` / `WriteCueConfigMethod` / `WriteMmcConfigMethod` / `WriteValidateMethod` / `WriteUtilityMethods` 同步生成宿主分支。产物 `LubanConfigLoader.GetAbilityConfig` 在无参兼容路径显式捕获旧技能配对；`GetCueConfig`、`GetMmcConfig` 和 `ValidateConfigs` 仅查询指定目录；`CreateAbilityLogicParam`、`CreateCueParam`、`CreateMmcParam`、`CreateAbilityTaskParam` 在实例化前解析同一宿主的参数，递归填充失败返回空，保持原错误传播。生成源和已纳入版本控制的 Emberheart 桥接产物同步调整，不改 Luban 表数据。

补充：`XParamFiller.ResolveParamType` 的旧兼容反射限定唯一的 `string` 签名，规避 `CueHelper` 多个同名重载的歧义。P2 生产接线稳定，待测：同名但不同类型与参数的宿主、单宿主重复注册/冲突、释放先后顺序、无宿主显式兼容、默认 JSON、生成器与产物一致性、Luban 嵌套 Cue/Catcher 与 NF.Config 时间轴。直接消息限流，已留共享交接记录 `gas-production-handoff.md`，独立验证待回传。

## P3：现有业务链与使用文档

以下是源码路径和应观察的结果，不是本次实测结果。

- **Emberheart**：场景先创建角色、再追加属性并授予技能；`DemoSceneManager` 的 Q 输入提交 `RequestActivateAbility(player, 1001)`。`DemoFireballLogic.ActivateAbility` 依次触发 `TaskDoCost`、`ApplyEffectToOwner`、`TaskDoCooldown`、`TryEndSelf`。`DemoCostMPConfig` 写入 30 MP 的扣费，`DemoFireDamageConfig` 修改施法者 50 HP，冷却 30 逻辑步。该示例不是敌方锁定技能，确认成功要看发布值、冷却与事件，不只看请求入队。保留原项目组合，不加新瞄准接口。
- **控制链**：`BattleTags.EvaluateRequirement` 读取所属 World 实时标签；`SCheckApplicationRequiredTags.Allows` 联合应用要求与 `ConfApplicationCondition`，`SCheckImmunityTags.Rejects` 命中免疫时拒绝，`SCheckEffectActive.Allows` 管理持续条件。技能阻挡与取消以实际资产标签匹配查询标签。验收应覆盖子标签命中父级、反向不成立、持续来源消失后不移除同名的其他来源，最终发布快照与逻辑步时点分开观察。
- **NF.Config**：`GasTableConfiguration.ReadCombat` 在整包合并后按命名空间字符串键解析，`InstallDuringInitialization` 交付纯配置；技能依赖时间轴 `TaskApplyEffects` 和 `CatchSelf`，效果使用 `LinearMagnitude` 和项目绑定的 Cue。基础/覆盖配方的预期 Mana 分别为 `64 → 53`、`64 → 48`，相对第 2 帧触发且 Cue 一次，废除初始标签关联时技能仍授予但不激活。缺引用由原映射拒绝，保留可选程序集边界。
- **文档**：包 README 使用当前 `Request*` 与帧发布模型替代旧服务教程；G003 给出单宿主配对、JSON/Luban/NF.Config 的接入与覆盖生命周期。历史标签不视为已经包含本轮改动。

交接：P3 条目仅记录待独立验证的场景和预期。尚未收到扩展点不足的独立证据，未改 Demo、NF.Config 包内容或新增通用接口。

## 独立反馈第 1 批：技能结束清理与驱散兼容

测试方回传：`baseline` 为 311/311，`p0-green` 为 74/81（JSON 与关闭路径通过，结束/取消 7 例失败），`p1-first` 为 47/53，`p1-bound` 为 114/127（含已修复的 4 个深复制用例）。P1.3b 的本地三包、五包、Win64 构建与 Player 冒烟通过。各批有重叠且不含全部后续改动，不能相加或当作最终通过。

- `STryCancelAbility.OnUpdate` / `STryEndAbility.OnUpdate`：原 `CollectDynamicTagRemovals` 无条件读取旧 `BTemporaryTag`，生产根没有该缓冲，导致命令未播放、状态未回收。两条路径改为收集有效技能，退出查询后复用 `CleanupAbilityHelper.RemoveSourcedTags`，由当前 World 的 `BattleTags.Context.RemoveSource` 按实体删来源，旧 World 仍按来源倒序移除对应缓冲项。随后播放移除活跃与请求标记的 ECB，再回调 `CancelAbility` / `EndAbility`。不保存会随其他删除失效的缓冲索引；删除两份 `TagRemoval` 和 `CollectDynamicTagRemovals`。回调异常也释放临时容器。
- `Execution.CanApply`：旧 `ConfRemoveEffectWithTags.tags` 是驱散的正向查询别名而不是 ASC 定义引用。根据 I006 存量回归，保留未知正查询不匹配的结果，不把未知编号滤成空集合导致匹配全部。显式要求数组、授予标签和 ASC 引用维持严格预检；空驱散条件仍匹配全部。`ThrowingAbilityDoesNotLeavePartialState` 的 create 分支按独立创建/启用两项回执解释，不将创建改为事务。

- `CleanupAbilityHelper.RemoveActivationTags`：输入本轮退出查询后的技能实体列表，仅处理有激活标签和 Owner 信息的技能。生产最后一个来源删除可能移除根缓冲，必须避开 `SystemAPI.Query` 迭代；旧缓冲索引不跨技能保存。

## 独立反馈第 2 批：P2 桥接与场景

测试会话随后回传 `p2-bridge.xml` 为 **348/358**。本批已通过双宿主、Emberheart 7/7、控制标签链、NF.Config 基础与覆盖包；生成器运行前后的桥接产物 SHA256 一致。由此确认 `DemoCostMPConfig` 兼容修复生效，P3 暂不需要新增生产接口。该批仍执行了旧 `CollectDynamicTagRemovals`，不包含上述清理与驱散补丁。10 个未通过项分为 7 个临时标签清理、1 个未知正码驱散兼容、2 个初始构造/注入失败后创建与启用非事务边界的断言。最后两例应分别观察创建成功与启用失败，并确认未挂 ASC、技能、原型和表现绑定。

## 最终复验：P0–P3 筛选用例通过

独立测试会话在补丁后重跑 Unity `2022.3.62f2c1` 隔离工程。`Logs/Hardening/final.xml` 单轮 361/361 通过，0 失败、0 跳过、0 不确定，用时 28.77 秒。生产回归 100/100、双宿主 4/4、JSON Workflow 4/4、Luban 13/13、Emberheart 7/7、NF.Config 官方表格 12/12；分组可能重叠，不能累加。这是 [GAS/ECS 相关筛选](../tests/gas-runtime-hardening.md)，并非全仓无筛选验证。

- **P0**：`STryCancelAbility.OnUpdate`、`STryEndAbility.OnUpdate`、`CleanupAbilityHelper.RemoveActivationTags` 对应的 7 个来源清理用例均按原断言通过，生产根不再依赖旧 `BTemporaryTag`。
- **P1**：`Execution.CanApply` 旧驱散正向查询按原断言通过。未知、非法定义仍在排队前拒绝且不创建根。初始技能构造或注入抛错的两例改为逐项检查：创建成功，启用失败，已创建的普通根没有战斗状态，随后显式回收；未将批量回执改为事务。
- **P2/P3**：双宿主隔离、JSON 和 Luban 路径、Emberheart 火球、控制标签链与 NF.Config 基础/覆盖场景均通过。桥接生成一致性沿用 `p2-bridge` 的独立记录。隔离 Assets 工程使用基线 NF.Config；工作区 Config 的 UPM 联装属于另一项验证。

`Logs/Hardening/final.log:99389` 记录 `Test run completed. Exiting with code 0 (Ok).`。测试完成后 Editor 进程滞留，外层 runner 返回 124。因此用例结果为通过，进程退出不记为正常。此轮只更新记录，不再改动已复验的生产代码。
