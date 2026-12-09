# P002 D015 内核服务修复计划

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [M1：核心接口与 NF 分层](#m1) | 已完成 | 未发布工作区，2026-12-05：[I003 实施记录](../implementations/I003-core-service-composition-fix.md#m1-核心接口与-nf-分层)与 [T006 验收结果](../tests/T006-core-service-composition-fix.md#m1-verification)。 |
| [M2：ID 通用域与业务域归属](#m2) | 已完成 | 未发布工作区，2026-12-05：[I003 实施记录](../implementations/I003-core-service-composition-fix.md#m2-implementation)与 [T006 验收结果](../tests/T006-core-service-composition-fix.md#m2-verification)。 |
| [M3：Carrier 实例按类型分域](#m3) | 已完成 | 未发布工作区，2026-12-05：[I003 实施记录](../implementations/I003-core-service-composition-fix.md#m3-implementation)与 [T006 验收结果](../tests/T006-core-service-composition-fix.md#m3-verification)。 |
| [M4：集成回归与文档收尾](#m4) | 已完成 | 未发布工作区，2026-12-05：[T006 集成回归](../tests/T006-core-service-composition-fix.md#m4-verification)已记录，D015 与受影响入口已回填；未发布。 |

迁移对照：[Carrier](#source-carrier) · [ID](#source-id) · [Tag、MMC、装配与 GAS](#source-assembly) · [测试源码](#test-migration) · [新建与回填的文档](#documents)。

## 范围与完成条件

- NF.Core → 架构与消息
- NF.Core → Carrier、Trait 与索引
- NF.Core → Identity 与 Tag
- NF.GAS → 架构与 ECS 调度（仅装配和调用适配）
- NF.GAS → Carrier、Tag 与桥接（仅回归现有路径）

以[现有 D015](../designs/D015-core-service-composition.md)和 [I002 的 2.1.0 实现](../implementations/I002-core-service-composition.md)为参考，不在计划或实施阶段提前修改现有设计、需求和索引。完成条件是：ID 层不内置业务使用规则；Carrier 的类型分区贯穿发号、存储和查询，现有 `int` 调用方不发生跨类型串数据；核心入口按标准 NF 结构组织；独立 Core 与 GAS 回归有实际证据。**本文件只计划变更，不标记实现或测试已完成。**

不实施 [R013 ECS 后端](../requirements/R013-ecs-carrier-extension.md)，不改 GAS 战斗逻辑、World/实体映射或 ASC 级联清理，不引入新的存档格式或旧档迁移。维持 [D015 的读写模式](../designs/D015-core-service-composition.md#carrier-两种读写模式)、[MMC 数值语义](../designs/D015-core-service-composition.md#mmc-数值写入)和 [R011 的持久标识边界](../requirements/R011-identity-system.md#标识边界)。

## 实施里程碑

<a id="m1"></a>

### M1：核心接口与 NF 分层

将三个服务契约及配套 Model、Utility 的定义集中到 `Assets/NexusFramework/API/`，接口与实现分开。以下是核心文件清单，不要求移除 `ArchitectureFactory.cs`，也不为凑目录移动 asmdef、包清单或无关辅助文件。

```text
Assets/NexusFramework/
├── Framework.cs
├── FrameworkArchitecture.cs
├── API/
│   ├── IIDService.cs
│   ├── ICarrierService.cs
│   ├── ITagService.cs
│   ├── ICarrierModel.cs
│   ├── ITagModel.cs
│   ├── IIDModel.cs
│   └── IMMCUtility.cs
├── Service/
│   ├── IDService.cs
│   ├── BaseCarrierService.cs
│   └── BaseTagService.cs
├── Model/
│   ├── BaseCarrierModel.cs
│   ├── BaseTagModel.cs
│   └── IDModel.cs
└── Utility/
    └── MMCUtility.cs
```

- 服务负责写操作、生命周期和跨组件协调；配套 Model 保存对应状态：Carrier 分区、实例路由和索引归 `BaseCarrierModel`，托管 Tag 挂载和反查归 `BaseTagModel`，通用域占用与键索引归 `IDModel`。业务不能经 Model 绕过服务直接修改状态。`MMCUtility` 经 `IMMCUtility` 提供纯计算，不持有实例状态。共同 Carrier/批次接口从实现文件抽离；不因目录移动而顺带重命名无关类型或命名空间。
- `RegisterCoreDefaults()` 按接口普通注册所需组件；架构的固定必需项仍是三项服务，Model / Utility 由使用它们的实现声明依赖。保留冻结、缺项诊断和正常生命周期，不引入新的初始化排序保证。
- **通过条件：** 核心接口无重复定义，移动现有文件时随附 `.meta` 并核对 GUID；Core、GAS 和测试工程能编译。核对 `IIdService` → `IIDService` 的注册、实现和调用迁移，以及默认装配、手工替换和依赖缺失的诊断。公开 API 的兼容与发布版本不沿用 2.1.0 的历史例外，涉及破坏性变更时先明确迁移方案。

<a id="m2"></a>

### M2：ID 通用域与业务域归属

基线：[CarrierManager.cs:73–74](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierManager.cs#L73-L74) 从 `IDService` 取 Carrier 域名；[IDService.cs:150–183](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/Identity/IDService.cs#L150-L183) 按业务域名硬编码写权、复用和键规则；[FrameworkArchitecture.cs:374–397](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/FrameworkArchitecture.cs#L374-L397) 写死了域授权。仅移动两条常量不能消除耦合。

- `BaseCarrierService` 自己定义并持有 Carrier 域约定与类型路由；`BaseTagService` 和 GAS 的 `EcsTagService` 分别提供自己的 Tag 域和规则。`IDService` 不引用 Carrier、Tag 或 GAS 的类型，不按 `carrier.*`、`core.tag`、`gas.tag` 分支，也不保存 Carrier 的实例类型或业务数据。它只处理通用域规则、权限、键映射、发号和回收。`carrier.type` 的**通用 Key ↔ ID 映射**仍可用 ID 服务，**域名、规则、用途与实例归属**不属于 ID 服务。
- 装配方按通用声明协调域写权：所属服务声明具体域或需要保留的子域范围，启动后仅允许持权者在该范围内开设分域。普通调用方可查但不能写受保护域，也不能先占尚未开设的子域；冲突声明在开始使用前报错，启动失败或关闭后撤销授权。保留 Base Tag 的键规则和 GAS 的配置 Code，不靠硬编码的 Tag 专用装配分支。
- **通过条件：** 用不含 Carrier/Tag 的应用域用例验证映射冲突、无键发号、按 ID/Key 回收及跨架构隔离；补测保留范围抢占和授权撤销。实际替换 Carrier 或 Tag 实现的域策略，不修改 `IDService`；同一组通用 ID 规则继续通过。参照 [AC-R012-03](../requirements/R012-core-service-composition.md#ac-r012-03-映射发号与隔离)。

<a id="m3"></a>

### M3：Carrier 实例按类型分域

- 每个已注册的 Carrier type 有独立的实例域；拟以 `carrier.instance/<规范化后的 typeKey>` 寻址，不用运行时 `typeId` 作为域名。重复注册同一类型返回原类型和域；不同类型各自保存实例、Trait、反查与回收状态。按类型取数、计数直接定位分区，不全表扫描；`GetAllCarriers()` 和未指定类型的 Trait 查询仍覆盖全部类型。
- 保留现有 `int carrierId` 调用方式，`0` 仍无效，同一架构内存活 Carrier 的句柄不能重号。建议由各实例域共用一个只负责发放**新号**的游标，各域独立占用与回收；不保留一个装有全部 Carrier 的全局实例域。Carrier 侧仅保留 `carrierId → 类型分区` 的轻量路由，供只接收句柄的查询、Trait 和索引操作使用，不复制实例数据。`GetCarrierTypeId` 读 Carrier 自己的路由，不靠 ID 层的实例类型标记。
- 销毁先从分区与路由摘除实例，保留注册索引、Tag 与销毁通知的既有清理次序。待回收项保留原域和句柄；清理与通知完成后才能归还原域，实时批次延至最外层提交退出。清理失败不复用，A 域释放的句柄不发给 B 域。托管存读仍按 `typeKey` 和稳定键重建，不写入运行时句柄。
- **通过条件：** 交替创建 A、B 两类实例并挂载同型 Trait，验证句柄不冲突、按类型查询不访问其他分区、只凭句柄能准确定位、显式跨类型查询仍有完整结果。销毁 A 时验证 B 的数据、索引与 Tag 不受影响；回调内、清理异常和批次内不提前复用。用例替换原 [跨类型复用测试](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/Tests/Core/IDServiceTests.cs#L185-L198)，核对释放的 ID 只在原域可复用；验证多类型存读、稳定引用和静默恢复 Tag。参照 [AC-R012-06/07](../requirements/R012-core-service-composition.md#ac-r012-06-托管-carrier-回归)。

<a id="m4"></a>

### M4：集成回归与文档收尾

- 在不安装 GAS 或 Entities 的 Unity 宿主验证 Core 默认装配。在原项目验证 GAS 装配、配置 Code、角色创建、施法、既有销毁保护和清理路径。回归载体批次、读写可见性及 MMC 五阶段，核对 Demo、测试夹具和公开 API 使用处不再走旧入口。参照 [R012 验收条件](../requirements/R012-core-service-composition.md#验收条件)；2.1.0 的历史验证不计入本轮通过证据。
- **通过条件：** Core 与 GAS 的回归有可复查的版本、环境和结果；失败或未执行项有原因和去向，不能标记为通过。完成后按实际落地结果修正 D015，再同步受影响的 R012、指南、开发索引和必要的问题记录；不改写 I002、既有测试轮次或发布快照的历史结论。

## 源码迁移清单

下文目标路径相对 `Assets/NexusFramework/`，GAS 和测试路径另注明。**迁移**是原职责和行为保留，只改文件位置或接线；**拆分**是把同文件的契约、实现或状态分开；**重构**是更换数据流或内部规则；**保留**是原地不动。以下都是计划，不代表目标文件已经存在。

<a id="source-carrier"></a>

### Carrier：接口、实例存储与存档拆分

| 旧文件、类型或成员 | 处置 | 目标文件及包含的旧代码 |
|---|---|---|
| [CarrierManager.cs:13](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierManager.cs#L13) 的 `ICarrierService`、`ICarrier`；[CarrierBatch.cs:6](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierBatch.cs#L6) 的 `ICarrier` 另一半 | **拆分，M1** | `API/ICarrierService.cs`：集中 `ICarrierService` 与 `ICarrier` 两处定义。保留 `ICarrierService : IService, ICarrier`、`ICarrier : ICarrierBatch`，以及现有类型、生命周期、Trait、索引、读写可见性和数值签名。接口不承载 JSON 存读。 |
| [CarrierBatch.cs:6](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierBatch.cs#L6) 的 `CarrierReadMode`、`ICarrierBatch`，以及 `CarrierPendingReference`、`CarrierTarget`、`CarrierOperationKind`、`CarrierOperation`、`CarrierBatchState`、`CarrierOperationResult`、`CarrierBatchResult` | **拆分，M1** | `API/CarrierBatch.cs`：保留值类型、请求和结果，以及待创建引用只在本批次或本帧解析的约定；`ICarrier` 的部分定义不在此重复。 |
| [CarrierBatch.cs:155](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierBatch.cs#L155) 的 `CarrierBatchExecutor` 及其 `ValueWrite` | **迁移，M1** | `Service/CarrierBatchExecutor.cs`：保留公共静态执行器、现有阶段顺序、原提交顺序结果和可选合并行为。不承载模型状态或回收时机，不改快照契约。 |
| [CarrierManager.cs:71](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierManager.cs#L71) 的 `BaseCarrierService` | **迁移 + 拆分 + 重构，M1–M3** | `Service/BaseCarrierService.cs`：保留 `canDestroy`、公开读写、Trait 创建/复制/销毁、`Submit` 执行协调、Tag/索引清理、事件和 JSON 存读；改用 Model 查写，不保留平行状态。`TypeDomain` 和实例域约定由本服务声明，不再取 `IDService` 常量。 |
| [CarrierManager.cs:76](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierManager.cs#L76) 的 `carrierTraits`、`carriersByType`、`traitReverseIndex`、`indexesByTable`；`RegisterType`、`AttachTrait`、计数及反查 | **拆分 + 重构，M1、M3** | 新建 `API/ICarrierModel.cs`、`Model/BaseCarrierModel.cs`。先迁存储；M3 用每类型分区替代三张全局实例/类型/Trait 表：分区持有实例到 Trait、分区内 Trait 反查及类型/域信息，模型只另存句柄到分区的路由。`indexesByTable` 仍是按表名注册的架构级索引表，不强拆到单一类型；索引可关联不同类型。 |
| [CarrierManager.cs:184](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierManager.cs#L184) 的 `CreateCarrier`、`DestroyCarrier`、`IsCarrierValid`、`GetCarrierTypeId`；`pendingReleases`、`batchDepth` | **重构，M3** | `BaseCarrierService` 改为在所属实例域申请和归还 ID。先定位类型分区，成功写入分区与路由后才返回句柄；写入失败不得留下可见半成品或可误发的占用。销毁摘除路由前取得原域；`pendingReleases` 由仅存句柄改为记录「原域 + 句柄」，批次深度、`canDestroy` 和通知仍归服务。 |
| [CarrierManager.cs:281](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierManager.cs#L281) 的 `GetCarriersByType`、`GetCarrierCount`、`GetAllCarriers`；[Trait 查询](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierManager.cs#L436)与 [MMC 读写](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierManager.cs#L345) | **重构数据访问，M3** | 原 API 留在 `BaseCarrierService`。按类型查询只触达一个分区；只带句柄的查询、Trait 增删读写均先经路由；多 Trait 交集在每个分区内做，再合并跨类型结果。保留返回快照/副本、不允许直接写回的边界，不承诺跨类型枚举顺序。 |
| [CarrierManager.cs:547](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierManager.cs#L547) 的 `SerializeCarrier`、`DeserializeCarrier`、`SaveToFile`、`LoadFromFile` 及引用转换 | **迁移 + 适配，M1、M3** | 方法继续留在 `BaseCarrierService`，改用路由、类型分区与全量句柄快照，读档仍经 `RegisterType` / `CreateCarrier` 恢复；沿用 `typeKey`、Trait 标识、`domain + key` 引用和 Tag 静默恢复。查询已有业务引用仍经 `IIDService`，不把无键 Carrier 句柄写入存档。 |
| [CarrierManager.cs:867](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierManager.cs#L867) 的 `TraitSerializationData`、`IdRefSerializationData`、`CarrierSerializationData`、`CarrierManagerSaveData` | **拆分，M1** | `API/CarrierSerializationData.cs`：这四个现有存档 DTO 集中放置，保留公开类型名、命名空间、字段名与 JSON 形状；JSON 存读逻辑仍归托管服务。拆分后不留一个空的 `CarrierManager.cs`。 |
| [DataTrait.cs:10](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/DataTrait.cs#L10) 的 `ICarrierNumericTrait`、`IDataTrait`、`IIdRefTrait`、`IdRef`；[ICarrierIndex.cs:9](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/ICarrierIndex.cs#L9) 的 `ICarrierIndex`、内部 `ICarrierIndexOwner` | **拆分/迁移，M1** | `API/IDataTrait.cs` 放 Trait 契约及引用值类型，`API/ICarrierIndex.cs` 放索引契约与内部接线接口。`DataTrait`、`ScriptableObjectDataTrait`、`BasicInfoTrait`、`CarrierIndex<TValue>`、`CarrierGroupIndex<TKey>` 与 `TraitTypeRegistry` 原地保留。`SetOwner(ICarrier)` 仍通过句柄判活，不要求索引理解类型域。 |
| Carrier 生命周期事件、Tag 事件与 `ICarrierEventCallback` | **保留公开类型** | 不改事件类型、负载或订阅入口；回调契约不接入新流程。收拢后的所在文件见 [I003](../implementations/I003-core-service-composition-fix.md#组件源码收拢)。 |

**同步边界：** Model 保存数据，服务保留现有同步与调用顺序。Carrier 在锁内更新分区、路由和反查，在锁外清外部索引、Tag 并发通知；Tag 在自身锁内判活和挂载，不能新增持有 Carrier 锁再进入 Tag 的反向调用路径。实例计数与路由不作为第二份实例存储；按类型读的成本不得随无关类型实例数增长。

<a id="source-id"></a>

### ID：通用服务、域状态与授权

| 旧文件、类型或成员 | 处置 | 目标文件及包含的旧代码 |
|---|---|---|
| [Identity/IDService.cs:7](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/Identity/IDService.cs#L7) 的 `IIdService` | **拆分 + 改名，M1** | `API/IIDService.cs`：保留通用查询、按键分配、显式绑定、无键发号、按 Key/ID 回收。M1 可先迁原签名；到 M3，Carrier 必须停止使用 `Allocate(..., typeId, ...)` 和 `TryGetTypeId`。这两个旧签名是否移除随公开 API 迁移裁决，不能为了兼容继续以它们做 Carrier 类型路由。 |
| [Identity/IDService.cs:30](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/Identity/IDService.cs#L30) 的 `IIdDomainConsumer`、`IdDomainAccess` | **拆分 + 重构，M1、M2** | `API/IdDomains.cs`：保留绑定到实际 ID 服务实例和撤销的机制；把现有单域注入改为按声明分配写权，支持精确域和指定的子域范围。域规则的输入只表达键规范、占用/回收、权限和发号需求，不引用 Carrier 或 Tag。 |
| [Identity/IDService.cs:62](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/Identity/IDService.cs#L62) 的 `IDService`；`CanWrite`、`GetOrCreateDomain`、`TryNormalizeKey` | **迁移 + 重构，M1、M2** | `Service/IDService.cs`：保留参数和授权校验、生命周期及公开操作；删除四个业务域常量及按域名判断的分支，改从声明解析规则。不一并删除应用自有域的默认行为，也不允许外部通过直接调用 `Deinit` 清空活跃服务。 |
| [Identity/IDService.cs:186](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/Identity/IDService.cs#L186) 的 `Entry`、`DomainState`、`mDomains` | **拆分 + 重构，M1–M3** | 新建 `API/IIDModel.cs`、`Model/IDModel.cs`。迁入稀疏占用表、键反查、游标和域内回收链；保留显式高位 ID 不扩密集数组、冲突不覆盖、固定 Code 可显式恢复、域内 LIFO 等现有通用行为。`Entry` 判活不应依赖 Carrier 的类型归属；不把业务实例或类型路由再存进 Model。 |
| [IdKey.cs](../../Assets/NexusFramework/Identity/IdKey.cs)、[KeyIndex.cs](../../Assets/NexusFramework/Identity/KeyIndex.cs)、[IdRegistry.cs](../../Assets/NexusFramework/Identity/IdRegistry.cs)、[IdAllocator.cs](../../Assets/NexusFramework/Identity/IdAllocator.cs)、[TypedAllocator.cs](../../Assets/NexusFramework/Identity/TypedAllocator.cs)、[IIdNamespaceAuthority.cs](../../Assets/NexusFramework/Identity/IIdNamespaceAuthority.cs) 及 `KeyIndexOptions`/`KeyIndexError`/`KeyIndexDiagnostics` | **保留** | 独立原语不因服务改造迁移或删除；`IIdNamespaceAuthority` 的来源判重用途不混入新域写权。默认服务不同时维护 `DomainState` 与另一份独立占用表。 |

**分域接线顺序：** 装配时由 Carrier 声明 `carrier.type` 与 `carrier.instance/` 保留范围，Base/GAS Tag 声明自己的精确域及不自动复用规则。实例域仅用于无键发号，不允许通过显式绑号绕过同架构 Carrier 的新号来源。运行时注册类型先确定规范键及所属分区，域和分区均可用时才对外返回成功；失败不得留下「类型可查但不能创建」的记录。仅新号共享游标，各分域优先用本域回收号；另一个架构、类型 ID 和 Tag Code 均不使用该游标。验证正数耗尽返回 `0`，不回绕或覆盖存活记录。

<a id="source-assembly"></a>

### Tag、MMC、装配与 GAS 调用方

| 旧文件、类型或成员 | 处置 | 目标文件及包含的旧代码 |
|---|---|---|
| [DataCarrier/ITagService.cs](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/ITagService.cs) 的 `ITagService` | **迁移，M1** | `API/ITagService.cs`：原接口和语义不变。`TagQuery`、`TagKey`、`RuntimeTagSlot` 保持原地，Tag Code 不变成 Carrier 类型 ID。 |
| [CarrierTagService.cs:11](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierTagService.cs#L11) 的 `BaseTagService`；`tagIndex`、`tagsByCarrier`、`carriersBySlot`、`ClearTagState`、`AddReverseEntry`/`RemoveReverseEntry` | **拆分 + 接线适配，M1、M2** | `Service/BaseTagService.cs` 保留 `InternTag`、判活、挂载/恢复、查询、事件与销毁入口，并声明 `core.tag`；新建 `API/ITagModel.cs`、`Model/BaseTagModel.cs` 接收正/反向挂载表、`TagRuntimeIndex` 及配对更新逻辑。保留仅 `None` 谓词的候选集与静默恢复，不把挂载数据放进 ID Model。 |
| [TagRuntimeIndex.cs:11](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/TagRuntimeIndex.cs#L11) 的 `TagRuntimeIndex`；`mAncestorsBySlot`、`TryIntern`、`EnsureAncestors` | **原地适配，M2** | 保留内部类型、祖先链算法及 `TagKey.Normalize`；改用新 `IIDService` 与所属 Tag 域的授权。祖先缓存随 Base Tag Model 生命周期清理；不把 Tag 层级、冒号和无效键规则移到 ID 服务。 |
| [CarrierMmc.cs:5](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierMmc.cs#L5) 的 `CarrierModifierOperation`、`CarrierModifier`、`CarrierMmc.TryEvaluate` | **拆分 + 接线适配，M1** | `API/IMMCUtility.cs` 声明计算接口，`API/CarrierModifier.cs` 接收现有枚举与值类型；`Utility/MMCUtility.cs` 接收 `TryEvaluate` 和 `IsFinite` 算法。改 `BaseCarrierService.ModifyValue` 从注册的 Utility 求值；保留阶段顺序、最后覆盖、除零/非有限输入及中间溢出规则。静态入口的对外迁移交 M1 API 裁决，不复制两套公式。 |
| [FrameworkArchitecture.cs:179](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/FrameworkArchitecture.cs#L179) 的 `Architecture`；`RegisterCoreDefaults`、`UseTagIdDomain`、`BindCoreIdDomains`、`RevokeDomainAccess` | **原地重构，M1、M2** | `FrameworkArchitecture.cs` 保留三项固定服务依赖并改用 `IIDService`，默认组合普通注册配套 Model、Utility；用通用声明收集/授权替代 `mTagIdDomain`、`UseTagIdDomain` 和按服务硬绑域。保留校验、回滚、关闭及撤销时序。`IOCContainer`、`TypeEventService`、`ArchitectureFactory` 不搬家，不为此次重排生命周期。 |
| [Framework.cs:199](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/Framework.cs#L199) 的 `ICanGetCarrier`、`ICanCreateCarrier`、Trait/Tag 能力接口及相关扩展方法 | **保留或窄适配，M1** | 定义留在根目录 `Framework.cs`，调用继续经 `ICarrierService` / `ITagService`；仅修正因契约迁移导致的引用。不重拆 `IService`、`IModel`、`IUtility`、事件、Command/Query 基类等通用 NF 原语。 |
| [GASArchitecture.cs:22](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/GASArchitecture.cs#L22) 的 `GASArchitecture.RegisterComponents`、`OnInitialized` | **原地适配，M1、M2** | 在 GAS 原文件注册 Core ID/Carrier Model 和 MMC Utility，以及现有 `EcsTagService`，不安装 `BaseTagModel` 或先注册 Base Tag 再覆盖；移除该调用点的 `UseTagIdDomain("gas.tag")`。保留 `canDestroy` 对已绑定 ASC 的限制和 `RegisterCarrierIndexes` → `BakeTagMap` 顺序。 |
| [EcsTagService.cs:23](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/Services/EcsTagService.cs#L23) 的 `EcsTagService`、`BindIdDomain`、`BindTagCodes`、`BakeTagMap` | **原地适配，M2** | 在 GAS 原文件声明/绑定 `gas.tag`；继续用配置 `Code` 显式绑定、沿用层级及 Native 容器。ECS 仍是 GAS Tag 权威存储，不复制进 `BaseTagModel`；`GASEntityMapModel`、World、技能及 GAS MMC 的数据路径不改。 |

**文件与 API 收尾：** 整文件移动保留 `.meta`；拆分出的新脚本使用新 GUID，先检查原 GUID 是否被资产引用，不把一个 `.meta` 复制给多个文件。逐个核对 `IIdService`、`IdDomainAccess`、`CarrierMmc`、`UseTagIdDomain` 的生产和测试引用；目录移动不改 C# 命名空间、目标 asmdef 或 UPM 边界。发布版本和破坏性迁移尚未裁决，不能把已发布 `2.1.0` 的例外当作许可。

<a id="test-migration"></a>

### 测试源码：哪些保留，哪些替换

| 现有或拟新增测试 | 迁移/补测内容 |
|---|---|
| [ArchitectureFactoryTests.cs](../../Assets/Tests/Core/ArchitectureFactoryTests.cs)、[CarrierTestHost.cs](../../Assets/Tests/Core/CarrierTestHost.cs) | 迁移显式装配和 `IIdService` 引用。保持缺任一必需服务启动失败；新增缺 Model/Utility 的依赖诊断、替换实现不要求 Base 私有依赖、回滚/关闭后授权不可用。 |
| [IDServiceTests.cs](../../Assets/Tests/Core/IDServiceTests.cs) | 保留应用域映射冲突、两种回收、稀疏绑定及实例隔离；把 `ReservedDomain_RequiresMatchingLiveAccessForEveryWrite`、`FixedDomain_SkipsReleasedExplicitIdsButAllowsExplicitRestoration` 改为显式注册通用规则的夹具。不迁原 `CarrierInstanceDomain_ReusesReleasedHandlesWithNewType` 的预期；共享新号与域内回收分别验证。 |
| 拟新增 `Assets/Tests/Core/CarrierTypeDomainTests.cs` | 用 A/B 域代替旧跨类型复用用例：A、B 顺序交错发号不碰撞，B 不能拿到 A 的回收号；A 销毁回调内、提交未结束及索引清理失败时不复用。补重复规范化键、非法/未注册类型、按类型路由不触达其他分区，以及两架构不共享分区。 |
| [CarrierIndexTests.cs](../../Assets/Tests/Core/CarrierIndexTests.cs)、[CoreTagTests.cs](../../Assets/Tests/Core/CoreTagTests.cs)、[CarrierTraitSerializationTests.cs](../../Assets/Tests/Core/CarrierTraitSerializationTests.cs) | 保留注册重名、故障索引仍通知、Tag 精确/祖先匹配（含多冒号键）、仅排除项候选集、静默恢复和稳定引用测试。扩成至少两种类型，验证销毁不串索引/Tag、交叉引用清理、JSON 往返后按新句柄正确路由。 |
| [CarrierMmcTests.cs](../../Assets/Tests/Core/CarrierMmcTests.cs)、[CarrierSnapshotTests.cs](../../Assets/Tests/Core/CarrierSnapshotTests.cs)、[EcsTagServiceTests.cs](../../Assets/Tests/Services/EcsTagServiceTests.cs) | 适配 `IMMCUtility` / 装配，不改已验证的算术与快照预期。GAS 测试核对固定 Code 及父子关系；角色创建、施法和销毁路径另留集成证据。 |

## 依赖与记录顺序

- M1 先建立契约、目录及装配骨架，保持可编译；M2 解除业务域硬编码并提供分域所需的通用能力；M3 再切换 Carrier 存储和实例路由；M4 验证集成结果。M3 开工前须验证共享新号来源、各域独立回收和仅凭 `int` 路由能同时成立，不以改成复合句柄或保留统一实例表绕过问题。
- M1 不提前改变域和回收行为，M2 在通用规则明确前不切换 Carrier 存储。每个切片先实现并记入 I003，再执行该切片验收并记入 T006；测试暴露问题时先修实现、更新 I003，再复测并向 T006 追加结果。

<a id="documents"></a>

## 文档清单与内容归属

| 文档 | 创建或更新时点 | 包含什么；怎样引用旧代码 |
|---|---|---|
| `docs/plans/P002-core-service-composition-fix.md`（本文件） | 现在；实施时只更新里程碑和接续项 | 待实施的变更、旧文件/类/方法到目标文件的对照、保留边界、测试迁移、文档回填时间。旧代码用现有位置和符号定位，不整段复制，也不把计划写成事实。 |
| **新建** `docs/implementations/I003-core-service-composition-fix.md` | M1 有首个实际切片后建，逐切片追加 | 记录实际移动、拆分、重构和保留项；用「旧文件/符号 → 新文件/符号 → 有意行为变化」追溯，例如 `CarrierManager.cs` 拆出哪些 DTO、`DomainState` 改了哪部分、`CarrierMmc` 的公式是否原样迁入。旧路径移动后以 `core-v2.1.0` / `gas-v2.1.0` 的发布快照或实施前提交为准。固定 `## NF 组件代码索引`，按架构、ID、Carrier、Tag/MMC 和 GAS 适配链接实际新源码；另记 API 迁移、偏差与遗留，不写测试步骤和结论。 |
| **新建** `docs/tests/T006-core-service-composition-fix.md` | I003 对应切片已写、开始记录实际验收时建 | 每轮记录提交/环境、关联 R012 条件与 P002 分域用例、前置/动作/预期、实际结果、日志或测试入口。注明旧 `IDServiceTests` 哪些回归沿用、跨类型复用预期为何替换，以及新增 A/B 分域用例。独立 Core、GAS 及未执行项分开记，不搬运 T005 的历史结果。 |
| **回填** [D015](../designs/D015-core-service-composition.md)、[R012](../requirements/R012-core-service-composition.md) | 实现与验收完成后 | D015 写最终 ID 域/授权、Carrier 分区及句柄、NF 分层与装配，没有落地的方案不写成正式设计；按实际公开契约、行为或验收增量修正 R012，不用修改历史验收来掩盖变更。 |
| **同步** [开发索引](../development-index.md)、[I001 源码入口](../implementations/I001-current-source-entrypoints.md)、[G002](../guides/G002-core-quickstart.md)、[G003](../guides/G003-gas-quickstart.md)、[IS001](../issues/IS001-core.md) | 同一收尾阶段，按实际影响更新 | 开发索引和 I001 的现行入口转向 I003 已验证路径；G002/G003 只更新有变化的注册或使用示例；IS001 如仍引用旧 `CarrierManager.cs` 则修链接，未验证的销毁快照分配问题不顺带关闭。 |
| **保留历史** [I002](../implementations/I002-core-service-composition.md)、[T005](../tests/T005-project-verification.md) | 不重写 | 分别保留 `2.1.0` 的实际实现和当时验证结论。本轮只由 I003、T006 作为新事实来源，不更新旧报告来覆盖迁移前状态。 |

本计划阶段只改 P002，不预建 I003、T006，也不改 D015、R012、指南、索引或源码。
