# I003 D015 内核服务修复实施记录

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [M1：核心接口与 NF 分层](#m1-核心接口与-nf-分层) | 已完成 | 未发布工作区，2026-12-05：实际迁移、接线、源码入口和迁移影响已记录；对外发布版本另议。 |
| [M2：ID 通用域与业务域归属](#m2-implementation) | 已完成 | 未发布工作区，2026-12-05：业务域声明、通用授权与实例类型归属已迁移。 |
| [M3：Carrier 实例按类型分域](#m3-implementation) | 已完成 | 未发布工作区，2026-12-05：按类型存储、发号路由与回收已落地。 |
| [组件源码收拢](#组件源码收拢) | 已完成 | 未发布工作区，2026-12-06：合并同职责文件，托管 Tag 去掉中间索引包装。 |

## 范围

- NF.Core → 架构与消息 → `Architecture`
- NF.Core → Carrier、Trait 与索引 → `ICarrier`、`BaseCarrierService`、`BaseCarrierModel`、`CarrierBatchExecutor`、`MMCUtility`
- NF.Core → Identity 与 Tag → `IIDService`、`IDService`、`IDModel`、`BaseTagService`、`BaseTagModel`
- NF.GAS → 架构与 ECS 调度 → `GASArchitecture`
- NF.GAS → Carrier、Tag 与桥接 → `EcsTagService`

实施入口：[P002](../plans/P002-core-service-composition-fix.md)。以 [D015](../designs/D015-core-service-composition.md) 和 [I002 的 2.1.0 实现](I002-core-service-composition.md)为对照；D015 与现行文档待收尾时同步。本页记录实际代码改动，验收另记。

<a id="m1-核心接口与-nf-分层"></a>

## M1：核心接口与 NF 分层

| 原文件或符号（实施前） | 实际迁移 |
|---|---|
| `DataCarrier/CarrierManager.cs` 的 `ICarrierService`、两处 `ICarrier` | 合入 `API/ICarrierService.cs`；保留服务契约、`int` 句柄及批次继承关系。 |
| 同文件的 `BaseCarrierService` 与实例、类型、Trait、索引字典 | 服务迁入 `Service/BaseCarrierService.cs`，继续拥有锁、销毁时序、批次回收和存读编排。四张字典由 `Model/BaseCarrierModel.cs` 持有，仍是迁移前的全局布局。本切片没有提前实现分域。 |
| 同文件的 `TraitSerializationData`、`IdRefSerializationData`、`CarrierSerializationData`、`CarrierManagerSaveData` | 拆入 [`API/CarrierSerializationData.cs`](../../Assets/NexusFramework/API/CarrierSerializationData.cs)，类型名、命名空间、字段与 JSON 表示不变。存档汇总改从当前句柄列表快照遍历。 |
| `DataCarrier/CarrierBatch.cs`、`DataCarrier/DataTrait.cs`、`DataCarrier/ICarrierIndex.cs` | 批次契约归 `API/CarrierBatch.cs`，执行器及 `ValueWrite` 归 `Service/CarrierBatchExecutor.cs`；Trait 接口和 `IdRef` 拆到 `API/IDataTrait.cs`，索引接口移到 `API/ICarrierIndex.cs`。现有 Trait 类、索引实现及事件类型原地保留。 |
| `Identity/IDService.cs` 的 `IIdService`、`IIdDomainConsumer`、`IdDomainAccess`、`IDService`、`DomainState`/`Entry` | `IIdService` 改名为 `IIDService`，同域授权契约进 `API/IdDomains.cs`，实现进 `Service/IDService.cs`，稀疏记录、映射、游标和回收链进 `Model/IDModel.cs`。原域名、固定 Code、复用、类型标记与权限校验保持不变。 |
| `DataCarrier/ITagService.cs`、`DataCarrier/CarrierTagService.cs` | `ITagService` 迁入 `API/`；`BaseTagService` 迁入 `Service/`。托管挂载正反向索引、反查维护与 `TagRuntimeIndex` 实例归 `Model/BaseTagModel.cs`，`TagRuntimeIndex` 的算法仍在原文件。 |
| `DataCarrier/CarrierMmc.cs` | `CarrierModifierOperation`、`CarrierModifier` 迁至 `API/CarrierModifier.cs`。原 `TryEvaluate` 公式迁入 `Utility/MMCUtility.cs`，通过 `IMMCUtility` 普通注册并供托管 Carrier 调用。 |
| `Architecture.RegisterCoreDefaults` 与 `GASArchitecture.RegisterComponents` | Core 默认显式注册三项服务、三个配套 Model 及 MMC。GAS 使用 ID/Carrier Model 与 MMC，不安装托管 Tag Model。未变更注册冻结、架构固定必需服务数量、GAS 原有 Tag 域选择、层级烘焙和销毁保护。 |

七个原脚本与各自的 `.meta` 一同迁移；拆分出的新文件、目录分配独立 GUID。C# 命名空间、Core/GAS asmdef 与包边界未改。Model 注册接口不公开字典或写入方法；各默认 Model 仅由命中对应服务契约的默认实现使用，拒绝第二个实例从具体类型注册键接入同一 Model。服务负责同步与清理。替换服务按自身依赖装配，不因架构固定清单被强制引入默认实现的配套组件。

### 源码迁移与使用影响

- 使用 `RegisterCoreDefaults()` 的 Core 装配不需增加手工注册；改用 `IIDService` 作为 ID 契约和注册键。手工选用 `IDService`、`BaseCarrierService`、`BaseTagService` 时，分别在同一架构按 `IIDModel`、`ICarrierModel`、`ITagModel` 注册配套默认 Model。Base Carrier 还要求注册 `IMMCUtility`。`new IDService()` 仍可独立使用，首次发号才创建独立 `IDModel`；若之后作为正式服务装配，原域状态交给注册的 Model，不重置已发句柄。
- 不再通过 `CarrierMmc.TryEvaluate()` 调用框架的静态入口；组件用 `GetUtility<IMMCUtility>()`，只需单独求值的代码可直接使用 `MMCUtility`。公式和 Trait 写入流程没有分叉。发布版本与对外兼容尚未决定。
- 遗留：`IDService` 的业务域常量与专用授权装配保留到 M2；`carrier.instance` 单域仍发放所有 Carrier 句柄，分区和按域回收由 M3 处理。M1 不改旧档协议、快照语义或 GAS 权威状态。

<a id="m2-implementation"></a>

## M2：ID 通用域与业务域归属

- `Architecture` 不再按默认 Carrier/Tag 类型决定域名；在注册表冻结后从组件实例收集 `IIdDomainConsumer.IdDomains`，拒绝精确域重名及精确域/前缀之间的交叠。全部声明校验后，通过 `IIDService.BindDomainReservations` 安装保留表，再给声明方交接凭证；全部交接成功后表才开放写入。默认业务服务拒绝跨架构换绑和覆盖现有有效凭证。失败或关闭后凭证随表撤销；若启动在 `IDService.Init` 之前失败，撤销时一并丢弃该次装配写入的临时域状态。
- `IDService` 删除业务域常量，按声明选择 `IdKey` 或普通文本键规范、是否自动复用以及写权限；未声明应用域沿用 `IdKey` 和域内 LIFO。精确域和未创建的保留子域均需本次装配签发的匹配凭证，前缀本身不可用作域。独立服务已有状态如果与保留范围冲突，拒绝装配而不覆盖旧记录；不冲突的应用域仍保留旧映射和游标。
- `BaseCarrierService` 自己声明 `carrier.type`、`carrier.instance` 和 `carrier.instance/` 保留范围。实例仍从同一个 `carrier.instance` 域发号和回收；`BaseCarrierModel.CarrierEntry` 保存实例所属类型与 Trait，销毁和查类型不再访问 ID 服务的类型标记。`IIDService` 仍保留通用类型标记方法，本轮不删除。
- `BaseTagService` 和 `EcsTagService` 分别声明 `core.tag`、`gas.tag`，均不自动复用，使用普通文本键；Tag 分级归一化和 GAS 固定 Code 烘焙留在原组件。移除 `UseTagIdDomain`；未装配的另一 Tag 实现不再占用域名。替代 ID 实现须接收装配下发的保留表并按其判权；定制业务域通过组件声明，而非修改默认 ID 实现。

遗留：本轮仅保留实例子域范围，未创建各类型子域，也未改变 Carrier 的存档格式、现有销毁通知前后关系或跨类型复用；M3 再切换实际地址和回收策略。

<a id="m3-implementation"></a>

## M3：Carrier 实例按类型分域

- `BaseCarrierService.RegisterType` 先用 `IdKey` 取得规范类型键，凭前缀授权打开 `carrier.instance/<typeKey>`，再登记类型映射与分区。同一规范键复用既有类型与分区；不再使用单一 `carrier.instance` 域发号，旧域名保留但不持有其写入凭证。
- `IdDomainDeclaration.ShareNewIds` 表示前缀的各子域仅共享新号游标。`IDModel.DomainState` 各自记录占用、各自回收；前缀内不允许按键发号或显式绑号，以免绕过共享游标。`IIDService.TryOpenDomain` 增加凭证校验后的开域能力；自定义 ID 服务需实现该入口并遵循共享顺序发号规则。
- `BaseCarrierModel.TypePartition` 持有本类型的实例、Trait 字典和 Trait 反查；全局 `Routes` 只映射句柄到分区。按类型查询直接读单一分区，跨类型 Trait 查询才合并各分区结果。业务注册的命名索引表仍归架构级 Carrier Model，现有 `int` 句柄接口未改。
- 销毁先摘除分区记录、Trait 反查和句柄路由，再清理外部索引与 Tag 并发出销毁通知。待回收记录存储原域与句柄；仅清理成功才回收，批次与恢复存档期间延至最外层操作退出。同类型可复用，其他类型不消耗本域回收号。
- 存档继续以 `typeKey`、稳定引用键和 Tag 键恢复，不落盘实例句柄。若自定义 Trait 回调销毁正在恢复的实例，恢复返回 `0`，不把旧档 Tag 挂到其他实例。

## 组件源码收拢

Core 的 C# 源文件由 46 个减至 31 个。保留 NF 的 API、Service、Model、Utility 分层和 `API/CarrierSerializationData.cs`；同一组件的契约、数据类型和事件按职责用 `#region` 归组，不再为单个小类型另建文件。

- 托管 Tag 不再经过 `TagRuntimeIndex`：`BaseTagService` 直接调用 `IIDService`，键只规范化一次；`BaseTagModel` 保存整数槽位的正反向索引和祖先链。`TagKey`、`TagQuery`、槽位类型及事件并入 `ITagService.cs`，保留公开类型和命名空间。
- 批次契约和载体事件并入 `ICarrierService.cs`；共享批次执行器并入 `BaseCarrierService.cs` 的独立区域，实时和快照夹具仍共用同一实现。MMC 修改项并入 `IMMCUtility.cs`，Trait 注册表并入 `DataTrait.cs`。
- 域声明和凭证并入 `IIDService.cs`，保留表直接索引授权对象，不再使用 `Claim` 包装。`KeyIndex` 的选项、错误和诊断结果归入其组件文件。已保留文件的 Unity `.meta` 不变。

## NF 组件代码索引

### 架构与装配

- [FrameworkArchitecture.cs](../../Assets/NexusFramework/FrameworkArchitecture.cs) · `Architecture.RegisterCoreDefaults`：普通注册 Core 默认配套组件。

### ID

- [IIDService.cs](../../Assets/NexusFramework/API/IIDService.cs) · `IIDService`、`IIdDomainConsumer`、`IdDomainReservations`：通用查号、发号、回收及域授权契约。
- [IDService.cs](../../Assets/NexusFramework/Service/IDService.cs) · `IDService`：按域校验并转入模型状态；[IDModel.cs](../../Assets/NexusFramework/Model/IDModel.cs) · `IDModel.DomainState`：域内占用、游标、映射与回收。

### Carrier、Trait 与批次

- [ICarrierService.cs](../../Assets/NexusFramework/API/ICarrierService.cs) · `ICarrier`：载体、Trait 与批处理读写入口。
- [BaseCarrierService.cs](../../Assets/NexusFramework/Service/BaseCarrierService.cs) · `BaseCarrierService`：协调实例、Trait、索引、销毁与存读；[BaseCarrierModel.cs](../../Assets/NexusFramework/Model/BaseCarrierModel.cs) · `BaseCarrierModel`：持有托管表。
- [BaseCarrierService.cs](../../Assets/NexusFramework/Service/BaseCarrierService.cs) · `CarrierBatchExecutor.Execute`：同文件的共享批次执行区，按操作种类执行已受理的批次。

### Tag 与 MMC

- [BaseTagService.cs](../../Assets/NexusFramework/Service/BaseTagService.cs) · `BaseTagService`：管理托管 Tag 挂载、查询和事件；[BaseTagModel.cs](../../Assets/NexusFramework/Model/BaseTagModel.cs) · `BaseTagModel`：托管挂载、反查和祖先链状态。
- [MMCUtility.cs](../../Assets/NexusFramework/Utility/MMCUtility.cs) · `MMCUtility.TryEvaluate`：按五阶段进行纯计算。

### GAS 装配与 Tag

- [GASArchitecture.cs](../../Assets/NexusFramework.GAS/GASArchitecture.cs) · `GASArchitecture.RegisterComponents`：装配所选 Core 组件和 ECS Tag 实现。
- [EcsTagService.cs](../../Assets/NexusFramework.GAS/Services/EcsTagService.cs) · `EcsTagService.BindIdDomain`：按改名后的 ID 服务契约绑定 GAS Tag 域。
