# R012 内核服务装配与标识

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 验收与证据 |
|---|---|---|
| [普通服务注册与生命周期](#服务装配与启动) | 已验证 | [AC-R012-01](#ac-r012-01-独立启动与缺失诊断)：[T006 M1/M4](../tests/T006-core-service-composition-fix.md#m1-verification) 装配回归及独立 Core 宿主；[T023](../tests/T023-is004-gas-config-integration.md) 的装配回归通过。 |
| [可扩展的启动必需项](#可扩展的启动必需项) | 已验证 | [AC-R012-04](#ac-r012-04-架构级必需项扩展)：T023 包含 `AdditionalRequirements_ArePerInstance_AndMatchExactKeys` 及三项 Core 契约缺省用例。 |
| [组件级依赖](#组件级依赖) | 已验证 | [AC-R012-05](#ac-r012-05-组件依赖校验)：T023 包含 `ComponentDependencies_AreValidatedBeforeInitialization_ByExactKey`。 |
| [托管 Carrier 行为](#托管-carrier-行为) | 已验证 | [AC-R012-06](#ac-r012-06-托管-carrier-回归)：[T006 M3](../tests/T006-core-service-composition-fix.md#m3-verification) 分域、索引与存读；[T020](../tests/T020-core-is001.md) 补充销毁清理和通知。 |
| [托管 Tag 行为](#托管-tag-行为) | 已验证 | [AC-R012-07](#ac-r012-07-托管-tag-回归)：T006 M1/M3 的托管 Tag 挂载、祖先链、反查与清理回归。 |
| [共同读写契约](#共同读写契约) | 部分验证 | [AC-R012-08](#ac-r012-08-读写可见性)：T023 的可控帧用例证明跨帧可见、乱序批次和失败引用隔离；MMC 和重复 Trait 有专项证据。[引用隔离专项](../tests/core-r012-reference-isolation.md)补证默认托管 Core 的描述输入、集合读副本与可控帧修改项。运行时 ScriptableObject 自定义序列化及批次回执隔离已通过专项测试；不外推到外部资产引用。生产 ECS 后端证据单列在 R013。 |
| [标识能力](#标识能力) | 已验证 | [AC-R012-03](#ac-r012-03-映射发号与隔离)：[T006 M2/M3](../tests/T006-core-service-composition-fix.md#m2-verification) 的映射、权限撤销、分域和回收隔离。 |
| [GAS 装配适配](#gas-装配适配) | 部分验证 | [AC-R012-09](#ac-r012-09-gas-装配回归)：[T006 M4](../tests/T006-core-service-composition-fix.md#m4-verification) 的原路径创建、施法及退出链路通过；当轮 Demo 数值异常仍按 IS002 跟踪，不由 R013 的生产后端证据覆盖。 |
| [公开 API 迁移](#公开-api-迁移) | 部分验证 | [AC-R012-10](#ac-r012-10-公开-api-变更核对)：四个 `core-v2.*` 标签的[公开签名逐项对照](#公开签名逐项对照)已完成；[专项记录](../tests/core-r012-reference-isolation.md)和友元交叉编译只覆盖部分消费者。非旧 DLL 或旧档兼容结论。 |

## 范围

- NF.Core → 架构与消息
- NF.Core → Carrier、Trait 与索引
- NF.Core → Identity 与 Tag
- NF.GAS → 架构与 ECS 调度（仅装配与调用适配）

## 目标与非目标

把 Carrier、Tag 和 ID 从专用创建、配置及清理路径移到普通服务装配。仅安装 Core 即可使用默认托管组合，不需要 Entities 或 GAS。框架统一校验「本架构启动必须提供什么」和「已装配组件声明依赖什么」，但不负责替装配方选择或补注册实现。

不引入全局手动启动或运行时热替换。现有 GAS 只适配注册和调用入口，不迁移 World、实体映射或战斗数据。通用 ECS 后端、GAS 数据迁移及 ASC 销毁级联属于 [R013](R013-ecs-carrier-extension.md)，不是 R012 的验收前置。移除专用清理路径不代表改变架构关闭事件与监听器清理的既有时序。

## 服务装配与启动

- **R012-01** 移除「内置组件」类别及其专用生命周期。装配方可显式选用 Core 提供的默认组合，也可用普通注册为必需契约提供替代实现。默认实现与替代实现均走普通注册、初始化及清理路径；**声明必需不等于注册实现**，缺项时不得自动补齐。
- **R012-02** `ICarrierService`、`ITagService`、`IIDService` 是每个架构不可移除的启动基线。必需项按注册契约校验，不绑定实现类型。架构用独立钩子装配组件；同一注册键不得重复注册，校验前冻结注册表与必需清单。缺项时须报告缺失契约，且不执行组件 `Init` 或架构 `OnInit()`；通过校验后先执行组件 `Init`，再执行架构 `OnInit()`。保留工厂创建即自动初始化的行为。

### 可扩展的启动必需项

- **R012-08** 应用或显式启用的扩展可以为当前架构追加必需契约，无需修改 Core，不得移除 Core 基线，也不改变其他架构的必需项。即使没有任何组件依赖某个追加项，也必须在启动时校验它。追加必需项与其实现注册仍是两个独立操作。

### 组件级依赖

- **R012-09** 参与装配的组件可以声明其必需依赖，目标可以是框架必需清单之外的应用组件。依赖按注册契约解析，不绑定实现类型，也不自动注册。装配完成后、组件初始化前，若依赖缺失，启动须失败，诊断须同时指出声明依赖的组件和缺失契约；未参与装配的组件不产生依赖要求。
- 依赖声明只用于校验注册是否存在，不约束组件初始化顺序，也不保证依赖已就绪。

## 托管载体与标签契约

**R012-03** 默认托管组合须通过共同契约提供下列能力。业务调用方不识别默认实现类型；除已列明的有意变化外，以现有业务行为为回归基线。

### 托管 Carrier 行为

`BaseCarrierService : ICarrierService` 保留载体类型注册、实例生命周期、Trait 挂载与查询、托管索引清理及事件语义。

### 托管 Tag 行为

`BaseTagService : ITagService` 保留 Tag 挂载、精确与父级匹配及载体销毁后的挂载清理语义。

### 共同读写契约

**R012-04** Carrier 契约区分实时与快照模式。Base 只提供实时模式，写入成功后即可读到结果。快照模式允许一次提交包含多个操作；服务收集本帧写入，按操作类型分组排序后统一执行。同帧可提交载体创建、Trait 挂载及对新条目的数值写入，不必等前项发布。同步查询只读上一帧发布结果，不等待本帧写入；尚未发布的新条目和值本帧查不到，下一帧才可见。实际 ECS 快照后端由 R013 交付。每个公开读写入口须说明何时可见，查询结果不得作为绕过服务的写入入口。

**R012-11** Trait 实例只由 Carrier 服务创建、持有和销毁；同一载体上的同类型 Trait 重复添加失败，不覆盖原实例或重置其值。Carrier 数值只保存当前值，不另存基础值。修改数值须提交修改项，由服务通过 MMC 工具计算最终结果；不允许直接写值或通过可变引用回写。

## 标识能力

- **R012-06** 默认 `IDService` 同时提供 **ID ↔ Key 双向索引**和**运行时发号**。无 Key 实例可获发 ID，不为发号虚构 Key。同一架构同一域内，冲突映射不得覆盖已有映射，存活的发号结果不得重复；索引与分配状态不跨架构共享。
- **R012-07** 沿用 [R011 的标识边界](R011-identity-system.md#标识边界)，由 ID 服务按域规则释放与复用。支持按 ID 回收，也支持按 Key 回收有映射的 ID；两种方式不得留下映射残留或产生重复释放。框架保留域只允许所属服务发号、绑定或回收；Carrier 句柄须在清理和销毁通知结束后才能回收。运行时 ID 不作为持久化身份。`IDService` 不依赖 ECS、不持有 `Entity`，也不拥有 Carrier 实例状态。拒绝冲突映射不等于识别重复注册的来源；[R011](R011-identity-system.md#重复注册契约)将来源判重留给加载入口。

## GAS 装配适配

- **R012-10** 现有 GAS 改用普通装配与相应调用入口，角色创建、施法与现有清理流程仍可执行；沿用原有 World、实体映射和战斗数据路径，不以迁移到 R013 后端作为通过条件。

## 公开 API 迁移

- **R012-05** 移除或破坏性调整的公开入口须列出替代用法和有意变化，见 [D015 迁移说明](../designs/D015-core-service-composition.md#公开-api-迁移)。从 2.0.0 到 2.1.0 的无兼容壳裁决仅适用于该次发行；[P002](../plans/P002-core-service-composition-fix.md) 的发布版本与对外兼容策略未裁决。旧档兼容单独裁决，不因 API 变更自动改变。

### 2.x 源码迁移补充（核对至 `f52c54c`）

2026-12-12 增补：以 Unity 2022.3.62f2c1 Editor 的 Roslyn、引用与编译符号，按 `NexusFramework.Tests` 友元程序集名编译每个标签的 `Assets/Tests/Core`，保留 NUnit 与 Test Runner 引用。四版原配均通过；仅替换为工作区 `Library/ScriptAssemblies/NexusFramework.dll` 后：

| 原版 | 测试源文件 | 不改源码交叉编译 |
|---|---:|---|
| 2.0.0 | 9 | 13 条 CS0246：`CarrierManager`、`TagRuntimeIndex` |
| 2.1.0 / 2.1.1 | 各 13 | 各 3 条 CS0246：`IIdService`、`TagRuntimeIndex` |
| 2.1.2 | 14 | 通过 |

`CarrierManager` 调用按下表迁到 `ICarrierService`，发号改用 `IIDService`；`TagRuntimeIndex` 属内部夹具依赖，不作为公共 API 移除计数，业务通过 `ITagService` 验证行为。诊断为编译器本轮报告，并非所有不兼容项。响应文件与日志见本机 `Logs/r012-x3i6qanw/<版本>/{Original,Current}Friend.{rsp,log}`。只验源码编译，不等于旧 DLL、旧档、运行时和第三方消费者均兼容。

工作区另以非友元 `Clean.Consumer` 实际编译运行当前写法，Core 独立包 235/235，见 [D017 复验矩阵](../designs/D017-architecture-deferred-shutdown.md#独立宿主与外部协调接口)。应用层沿用 `Architecture.RegisterCoreDefaults()` 与 `GetService<ICarrierService>()`，不要直接构造 `IdDomainAccess`、绑定 `IdDomainReservations` 的内部消费者或读取 `BaseCarrierModel.Partitions`；它们不在外部 API 内。扩展包依赖内部协调能力，不能用公开签名未移除推断历史 `core-v2.1.2` 能与工作区 ECS 混装。未逐一编译所有旧消费者，AC-R012-10 仍是部分验证。

| 比较区间 | 替代入口及行为边界 |
|---|---|
| `core-v2.0.0` → `core-v2.1.0` | [I002](../implementations/I002-core-service-composition.md#api-迁移与-core-示例)列出 Manager、专用获取器、外部指定 ID、Trait 实例及索引扩展迁移。补充：`CarrierTagService` 两种构造改为普通注册 `ITagService` → `BaseTagService`，不再手工传 Manager、KeyIndex 或注入回调；监听 `CarrierTagAddedEvent`、`CarrierTagRemovedEvent`、`CarrierDestroyedEvent`。`SerializeCarrier`、`DeserializeCarrier`、`SaveToFile`、`LoadFromFile` 仅在 `BaseCarrierService` 使用，不要求替代后端支持。 |
| `core-v2.1.0` → `core-v2.1.1` | Core C# 差异限于 `DataCarrier/CarrierManager.cs`，未发现公开签名移除；不据此断言运行行为完全一致。 |
| `core-v2.1.1` → `core-v2.1.2` | [D015](../designs/D015-core-service-composition.md#公开-api-迁移)的服务、Model、MMC、发号及批次迁移在此区间已出现。`IIdDomainConsumer` 需提供 `IReadOnlyList<IdDomainDeclaration> IdDomains`，`BindIdDomain` 和 `IdDomainAccess.Allows` 的服务参数均换为 `IIDService`；不要直接调用 Base Tag 的显式绑定实现。`Queued(int)` 不提供回执；带回执重载在完成后读 `Receipt.Results`，不是 `Queued` 对象的 `Results`。 |
| `core-v2.1.2` → `f52c54c` | 上述 Core 入口未发现新增签名移除。`CarrierOperationResult.Success` 已按 `Status` 判断，成功可无句柄；需要载体的业务仍需另查句柄有效性。 |

### 公开签名逐项对照

2026-12-13，按上文四份原配 `NexusFramework.dll` 与工作区 Editor DLL 做相邻集合差。标签 Core 源文件分别为 29、32、32、31 个，逐文件与 `git show <标签>:<路径>` 核对（统一换行）。复核方法：每版单独加载，遍历 `GetExportedTypes()`，记录类型全名、基类、接口集合和修饰符；以 `DeclaredOnly` 取 public、protected、protected internal 的实例及静态构造器、方法、访问器和字段，比较签名、方法泛型约束、参数名、默认值和常量。属性按访问器计，接口与实现各计，替换为一减一增；不是用户需要修改的行数。结果不覆盖条件编译的其他平台、特性、二进制布局或未编译的第三方源码。

| Core 版本 | 记录数 | 相对上版减少 / 增加 |
|---|---:|---:|
| `core-v2.0.0` | 627 | 基线 |
| `core-v2.1.0` | 715 | 123 / 211 |
| `core-v2.1.1` | 715 | 0 / 0 |
| `core-v2.1.2` | 831 | 19 / 135 |
| 工作区 | 831 | 0 / 0 |

#### 2.0.0 → 2.1.0

下表合并接口与实现的同名成员。替代写法以工作区为目标；只升级到 2.1.0/1 时用 `IIdService`，不要提前引用 `IIDService`。

| 旧声明或使用点 | 替代及有意变化 |
|---|---|
| `IArchitecture`、`Architecture` 的 `GetCarrierManager()`、`GetTagService()`、`GetIdRegistry()` | 分别改 `GetService<ICarrierService>()`、`GetService<ITagService>()`、`GetService<IIDService>()`。旧 `IdRegistry`、`KeyIndex` 类型没有被删除；自建索引不等于架构的域授权。 |
| `Architecture.CreateTagService(KeyIndex)`；抽象 `OnInit()` | 删除专用工厂重写，在新增 `RegisterComponents()` 里注册替代实现或调用 `RegisterCoreDefaults()`；`OnInit()` 变为可选虚方法，注册移出，只保留启动逻辑。`Require<TContract>()`、`GetAdditionalRequiredContracts()` 追加必需键；`IComponentDependencies.RequiredContracts` 声明组件依赖。用 `OnStartupRollback(Action)` 回滚启动副作用；状态分支补 `InitializationFailed`、`ShutdownFailed`。 |
| `CarrierManager()`、`(byte frameworkId)`、`(IdRegistry registry)`；`ICarrierManager` | 改为 `ICarrierService` 注册 `BaseCarrierService(canDestroy: …)` 或默认构造调用；不传框架号或共享注册表。原可派生类改为密封实现，定制后端实现 `IService`、`ICarrier`（含 `ICarrierBatch`）组成的服务契约。 |
| `CarrierTagService(ICarrierManager)`、`(ICarrierManager, KeyIndex)`；`ITagService` | `RegisterService<ITagService>(new BaseTagService())`。替代实现按 `IService` 关联所属架构；不再继承 `IDisposable`。 |
| 两个实现的 `Initialized`、`Init`、`Deinit`、`Dispose`，Manager 的 `SetTagService`、`SetEventCallback`，Tag 接口及实现的 `SetEventCallback` | `ICanInit` 生命周期交宿主驱动，业务不再手工初始化、注入互引或释放；`ICarrierEventCallback` 类型仍在，监听改用架构 `RegisterEvent<CarrierDestroyedEvent>`、`RegisterEvent<CarrierTagAddedEvent>`、`RegisterEvent<CarrierTagRemovedEvent>`。 |
| Manager 接口及实现的 `RegisterType`、`IsTypeRegistered`、`GetTypeId`、`GetTypeName`、`GetCarrierTypeId`；`CreateCarrier(string)`、`CreateCarrier(int)`、`DestroyCarrier`、`IsCarrierValid`、`GetCarrierCount`、`TotalCarrierCount`、`TotalTraitCount`、`GetAllCarriers`、`GetCarriersByType` | 通过 `ICarrierService` 同名调用；同步创建拿运行时句柄，快照后端先检查 `ReadMode`，写入用 `Submit`，发布后查询。 |
| Manager 的 `CreateCarrier(int, ulong)`；`CanCreateCarrierExtension.CreateCarrier` 三个 `uniqueId` 重载：`IArchitecture + string`、`ICanCreateCarrier + string/int` | 去掉末尾 `ulong`，由服务返回 `int`，不再返回指定 ID 是否创建成功。持久键单独维护，不能把旧 ID 截断后当句柄。 |
| Manager 与 `CanManageCarrierTraitExtension.AddTrait<T>(int, T)` | `AddTrait<T>(id)`，服务另有 `AddTrait(id, typeof(T))`；由服务创建，重复添加失败。数值 Trait 实现 `ICarrierNumericTrait.TryGetValue/TrySetValue` 供后端使用；业务用 `ModifyValue` 提交修改项、`TryGetValue` 重读。 |
| Manager 的 `GetTrait<T>`、`HasTrait<T>`、`RemoveTrait<T>`、`GetAllTraits`、`GetTraitTypes`、`FindCarriersWithTrait<T>`、`FindCarriersWithTraits` | `ICarrierService` 同名入口；读结果不是活实例写通道，移除或写值走服务。 |
| Manager 的 `RegisterIndex`、`UnregisterIndex`、`GetIndex`、`TryGetIndex<TIndex>`、`GetAllIndexes` | 托管组合经 `ICarrierService` 同名调用；不要推断其他后端支持托管索引。 |
| `CanGetCarrierExtension.RegisterCarrierType`；`CanGetCarrierIndexExtension.RegisterCarrierIndex<TIndex>`、`TryGetCarrierIndex<TIndex>`、`UnregisterCarrierIndex` | 接收者由 `ICanGetCarrier` 分别收紧到 `ICanCreateCarrier` 和 `ICanManageCarrierTrait`（包括 TryGet）；移到有能力的命令或装配路径，不给只读查询强转。 |
| Manager 的 `SerializeCarrier`、`DeserializeCarrier`、`SaveToFile`、`LoadFromFile` | 仅托管 `BaseCarrierService` 同名入口，显式检查实现或提供后端自己的存储适配。 |
| `CarrierTagService` 的 `InternTag`、`GetTagKey`、`TryGetTagId`、`MatchesOrIsAncestor`、`IsCarrierKnown`、`AddTag(s)`、`RemoveTag(s)`、`RestoreTags`、`GetTags`、`GetTagCount`、`HasTag`、`HasExactTag`、`HasAllTags`、`HasAnyTag`、`HasNoneTags`、`FindCarriersWithTag`、`FindCarriersWithTags`、`OnCarrierDestroyed` | `ITagService` 对应同名成员，单项与复数重载分别保留。销毁清理由服务协作触发，不手动重复通知；快照后端读发布结果。 |
| 新增批次与求值 | `ICarrierBatch.Submit` 接受 `CarrierOperation`：`CreateCarrier`、`AddTrait`、`ModifyValue`、`AddTag`、`DestroyCarrier`。`CarrierTarget` 可由句柄或 `CarrierPendingReference` 转换；`CarrierOperationKind` 表示操作类别。`CarrierBatchExecutor.Execute` 为同步执行入口。按 `CarrierBatchResult.State` 区分 `CarrierBatchState`，读 `OperationCount`、`Results` 和 `CarrierOperationResult.Success/CarrierId`。`CarrierModifier` 的 `Operation/Value` 对应 `CarrierModifierOperation` 的 `BaseOverride`、`BaseAdd/BaseSubtract`、`Multiply/Divide`、`FinalAdd/FinalSubtract`、`FinalOverride`。 |
| 新增域服务 | `IDService` 实现 `IIdService`，`IIdDomainConsumer.BindIdDomain` 接收授权，`IdDomainAccess.Domain/Allows` 核对所属域；当时的 `UseTagIdDomain` 与 `CarrierMmc.TryEvaluate` 迁移见下表。 |

#### 2.1.0 → 2.1.1

不改调用签名。`BaseCarrierService.Submit` 和 `DeserializeCarrier` 将回收延后，释放前先摘下本轮记录；恢复回调销毁目标后不再继续写入复用句柄。反序列化返回 0 应按失败处理，不假定回调前取得的对象仍存活。

#### 2.1.1 → 2.1.2

| 旧声明或新增点 | 替代及有意变化 |
|---|---|
| `IIdService` 与 `IDService` 实现关系 | 改注册键、泛型参数、依赖声明和实现为 `IIDService`。`TryGetId`、`TryGetKey`、`TryGetTypeId`、`IsAlive`、`Intern`、`TryBind`、`Allocate`、`Release(domain, int)`、`Release(domain, string)` 同名迁移，保留可选授权。`IDService.RequiredContracts` 要求 `IIDModel → IDModel`。 |
| 自定义 ID 服务 | 补 `BindDomainReservations`、`TryOpenDomain`。用 `IdDomainReservations.BelongsTo`、`IsReserved`、`TryGetWritePolicy` 核对身份、保留与写策略，不在实现里硬编码业务域。 |
| `Architecture.UseTagIdDomain(string)`、`BaseTagService.BindIdDomain(IIdService, IdDomainAccess)` | 删除手动选域及具体类直调；Base Tag 声明 `core.tag`，由装配调用显式接口。要换域则注册声明自身域的 Tag 实现，不修改默认实现的授权。 |
| `IIdDomainConsumer.BindIdDomain`、`IdDomainAccess.Allows` | 首参改 `IIDService`；消费者新增 `IReadOnlyList<IdDomainDeclaration> IdDomains`。声明 `Name`、`ReuseReleasedIds`、`KeyMode`（`IdDomainKeyMode.IdKey/PlainText`）、`IsPrefix`、`ShareNewIds`；按 `access.IsPrefix` 区分前缀与精确授权。重叠域启动失败。 |
| `BaseCarrierService`、`BaseTagService` 的装配 | 默认组合新增 `ICarrierModel → BaseCarrierModel`、`ITagModel → BaseTagModel` 与上述 ID Model；`BaseCarrierService` 新增域消费及 `ICarrierBatchCapabilities.Supports`，不要仅凭枚举值判断支持。 |
| 静态 `CarrierMmc.TryEvaluate` | `GetUtility<IMMCUtility>().TryEvaluate(current, modifiers, out result)`，注册 `MMCUtility`；计算不等于提交。Tag 输入可用新增 `TagKey.TryNormalize(key, out normalized, out error)` 校验。 |
| `CarrierBatchResult.Queued(int)` 仍可用 | 无回执旧重载不保证可跟踪。异步实现用 `Queued(Guid, long, long, int, out completion)` 和 `CarrierBatchCompletion.Complete(results, error)`；消费 `Receipt` 的 `Architecture`、`ExecutionFrame`、`Sequence`、`OperationCount`、`TryRegisterCompletion`、`IsCompleted`、`Results`、`Error`。 |
| 批次新增操作与结果 | `CarrierOperation` 及 `CarrierOperationKind` 补 `RemoveTrait`、`RemoveTag`、`AddSourcedTag`、`RemoveSourcedTag`、`EvaluateRule`、`ModifyValuesAtomically`。新增 `Source`、`Rule`、`Parameter`、`Reads`、`Writes`；`CarrierField(Target, TraitType, Key)` 与 `CarrierValueWrite(Field, Modifiers)` 描述字段和写集。`CarrierOperationResult(status, carrierId)` 按 `Status` 区分 `ValidationFailed`、`Succeeded`、`Conflict`、`Superseded`、`Cancelled`、`PublicationFailed`。 |
| `Architecture` 新实现 `IArchitectureLifecycleCoordinator` | `Architecture.RequestShutdown()` 或 `ArchitectureFactory.RequestDestroyArchitecture(byte)` 替代回调内同步关闭。`ShutdownRequest.State` 区分 `Rejected`、`Queued`、`Completed`；检查 `IsCompleted` 后看 `Success/Error`。外部协调器可用 `Rejected`、`CreateQueued(out complete)`、`Completed(error)`；实现 `IsClosing`、`HasProtectedExecution`、`IsLifecycleTransitioning`、`ProtectExecution`、`ProtectNotification`、`SendProtectedEvent`、`RequestShutdown`、`IsInitializing`、`IsDeinitializing`、`RegisterShutdownPreparation`，见 [D017 外部协调接口](../designs/D017-architecture-deferred-shutdown.md#独立宿主与外部协调接口)。 |

#### 2.1.2 → 工作区

上述记录无增减。关闭意图生效后拒绝新工作，已受理批次继续收尾；回调中不要同步销毁。`Success` 检查状态而非推断句柄。Core 对 ECS、Config 的友元桥接不是对外发布的 API；`NexusFramework.ECS.Tests` 是 ECS 友元，而 [ExternalHost.Tests](../../Assets/Tests/ECSExternalHost/ExternalHost.Tests.asmdef) 对两个包均非友元。

#### 外部源码迁移示例

以下片段在 `Architecture` 派生类内，导入 `NexusFramework`、`NexusFramework.DataCarrier`、`NexusFramework.Identity`。旧 `OnInit` 注册与 `GetCarrierManager().CreateCarrier(typeId, uniqueId)` 分拆为装配和业务提交：

```csharp
protected override void RegisterComponents() => RegisterCoreDefaults();

protected override void OnInit()
{
    var carriers = GetService<ICarrierService>();
    carriers.RegisterType("sample:unit");
    var pending = new CarrierPendingReference();
    var batch = carriers.Submit(new[]
    {
        CarrierOperation.CreateCarrier("sample:unit", pending),
        CarrierOperation.AddTag(pending, "sample.visible")
    });
    if (batch.State == CarrierBatchState.Queued)
        batch.Receipt?.TryRegisterCompletion(receipt => Observe(receipt.Results));
    else if (batch.State == CarrierBatchState.Executed)
        Observe(batch.Results);
}

private static void Observe(System.Collections.Generic.IReadOnlyList<CarrierOperationResult> results)
{
    if (results.Count != 2 || !results[0].Success || !results[1].Success) return;
    int runtimeId = results[0].CarrierId;
    // 只在本架构内使用 runtimeId，持久化另存业务键。
}
```

默认托管组合即时完成。ECS 组合须把提交移到 `TryBeginFrame()` 成功后的业务阶段，不能照搬 `OnInit` 时点；完整例子见 [独立宿主夹具](../../Assets/Tests/ECSExternalHost/ExternalEcsHostTests.cs)。应用普通域直接 `GetService<IIDService>().Intern("sample.items", "sample:potion")`；若要独占域，在已注册的 `AbstractService` 上实现 `IIdDomainConsumer`，例如：

```csharp
public System.Collections.Generic.IReadOnlyList<IdDomainDeclaration> IdDomains { get; } =
    System.Array.AsReadOnly(new[] { new IdDomainDeclaration("sample.private") });
private IdDomainAccess access;
public void BindIdDomain(IIDService ids, IdDomainAccess grant)
{
    if (!grant.Allows(ids, "sample.private")) throw new System.InvalidOperationException();
    access = grant;
}
public int Allocate() => Architecture.GetService<IIDService>().Allocate("sample.private", access: access);
```

## 验收条件

### AC-R012-01 独立启动与缺失诊断

1. 仅安装 Core，显式选用默认组合，通过工厂创建架构；返回实例已初始化，无需另行启动。
2. 在有效装配中逐一缺省三项 Core 必需服务；各次均在组件 `Init` 和架构 `OnInit()` 前失败，诊断指出缺失契约，不补注册默认实现。
3. 逐一通过普通注册用兼容实现替代默认实现；各次均可启动，按正常流程关闭时，参与装配的服务均经过普通初始化和清理路径。核对 Core 不再为这三项保留专用创建或清理分支。
4. 记录装配、组件 `Init` 和架构 `OnInit()` 的顺序；架构 `OnInit()` 能访问已初始化组件。装配时重复注册同一键、初始化期间或启动后再次注册，均不得覆盖已选实现或加入新组件。

### AC-R012-02 托管行为与 GAS 回归

保留原回归验收的汇总入口；[托管 Carrier](#ac-r012-06-托管-carrier-回归)、[托管 Tag](#ac-r012-07-托管-tag-回归)和 [GAS 装配](#ac-r012-09-gas-装配回归)分别执行、分别记录结果。

### AC-R012-03 映射发号与隔离

在两个架构中使用同名应用域。验证 Key 与 ID 双向往返，分别尝试同 Key 不同 ID、同 ID 不同 Key，原映射均不变。为同域多个无 Key 实例发号，存活 ID 不重复，且未新增虚构的 Key 映射。分别按 ID 和 Key 回收有映射的记录，确认两个方向均不可再查且重复回收失败；按支持复用的域规则验证重新发号。写入或清理一方不改变另一方的映射或分配状态。验证普通调用方不能写入框架保留域，且销毁事件回调内创建载体不会复用正在通知的旧句柄。核对 `IDService` 不持有 ECS 或 Carrier 实例状态，也不按业务域名决定授权。组件声明重叠域时，启动须在组件初始化前失败；未获授权的调用方不能抢占保留子域，关闭或启动失败后旧授权不可写。分别创建两种 Carrier，核对存活句柄不重号、按类型查询只返回目标类型、销毁的句柄只在原类型域复用。

### AC-R012-04 架构级必需项扩展

创建两个架构，只有 A 由应用或已启用扩展追加一个必需契约，且没有组件声明依赖该契约。两者都只注册 Core 基线时，A 在组件初始化前失败并指出缺失契约，B 正常启动；为 A 普通注册相应实现后可启动。追加要求不能替代 Core 基线：省掉任一 Core 必需服务仍不得启动。

### AC-R012-05 组件依赖校验

组件 A 声明依赖不在架构必需清单中的契约 B。装配 A 而不提供 B 时，在组件初始化前失败，诊断包含 A 与 B；补注册任一符合 B 契约的实现后可启动。另一份装配不注册 A 或 B，也可正常启动。本条件不以初始化先后判定通过。

### AC-R012-06 托管 Carrier 回归

仅通过共同契约注册载体类型、创建实例、挂载并查询 Trait，建立托管索引后销毁实例。对照现有基线核对查询结果、销毁后实例不可查询、索引清理及事件先后；仅豁免 [API 迁移说明](#公开-api-迁移)中已列明的有意变化。

### AC-R012-07 托管 Tag 回归

仅通过共同契约为载体挂载子级 Tag，验证精确查询和父级匹配；销毁载体后查不到该实例的 Tag 挂载关系。对照现有基线核对相关可观测事件，有意变化须列入迁移说明。

### AC-R012-08 读写可见性

1. 使用可控制帧发布的验证实现，在第 N 帧对已有值提交更新。同帧查询不等待写入，仍返回上一帧的值；第 N+1 帧重读返回新值。Base 在写入成功后立即可查。
2. 在同一帧用一个包含多个操作的提交，乱序提交新载体创建、Trait 挂载及对新条目的 MMC 写入。第 N 帧查不到新条目和值；批次按操作类型执行，第 N+1 帧直接读到最终值，成功事件回调中重读也能看到结果。创建失败时，对该待创建目标的后续写入不得影响其他载体。
3. 用至少两轮连续求值验证 MMC 阶段顺序和单一当前值；重复添加同一类型的 Trait 必须失败且不改变原值。确认调用者不能通过输入或查询结果中的可变引用回写。

### AC-R012-09 GAS 装配回归

用新装配启动现有 GAS，执行角色创建、施法与现有清理流程，核对仍使用原 World、实体映射及战斗数据路径；不依赖 R013 后端，也不以 ASC 销毁级联作为验收项。

### AC-R012-10 公开 API 变更核对

以 2.x 公开 API 为基线，逐项核对移除和破坏性变更的入口。每项均能在迁移说明中找到替代用法及有意改变的行为；不以 API 迁移说明代替旧档兼容结论。

## 关联设计

默认装配入口、必需契约清单、标识域和 MMC 五阶段处理顺序见 [D015 内核服务装配、标识与 Carrier 读写](../designs/D015-core-service-composition.md)。接口签名和原语复用方式在设计中细化。

来源：[B003 Carrier 内核与 ECS 扩展的拆分](../brainstorms/B003-carrier-kernel-and-ecs-extension.md)及 R012 需求拆解。
