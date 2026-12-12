# D015 内核服务装配、标识与 Carrier 读写

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [装配与生命周期](#装配与生命周期) | 已完成 | 未发布工作区：默认装配、冻结校验及独立 Core 启动见 T006。 |
| [ID 域与回收](#id-域与回收) | 已完成 | 未发布工作区：组件声明域规则、授权与撤销见 T006。 |
| [Carrier 实例按类型分域](#carrier-实例按类型分域) | 已完成 | 未发布工作区：按类型分区、句柄隔离与原域复用见 T006。 |
| [Carrier 两种读写模式](#carrier-两种读写模式) | 已完成 | 未发布工作区：实时与可控帧验证实现已回归；生产 ECS 后端不在本轮。 |
| [MMC 数值写入](#mmc-数值写入) | 已完成 | 未发布工作区：五阶段和单一当前值已回归。 |
| [托管回归与 GAS 适配](#托管回归与-gas-适配) | 已完成 | 未发布工作区：GAS 接线与 Demo 链路通过；不包含 Demo 数值问题。 |

## 范围

- NF.Core → 架构与消息
- NF.Core → Carrier、Trait 与索引
- NF.Core → Identity 与 Tag
- NF.GAS → 架构与 ECS 调度
- NF.GAS → Carrier、Tag 与桥接

本文描述 [R012](../requirements/R012-core-service-composition.md) 在 [P002 修复](../plans/P002-core-service-composition-fix.md)后的未发布方案。`2.1.0` 以[发布时的 D015](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/docs/designs/D015-core-service-composition.md)和 [I002](../implementations/I002-core-service-composition.md)为准。通用 ECS 快照后端、GAS 权威数据迁移、ASC 级联与旧档迁移不在本轮；快照契约仍以可控帧实现验证，生产后端由 [R013](../requirements/R013-ecs-carrier-extension.md)交付。

## 装配与生命周期

| 谁声明 | 建议形式 | 生效范围 |
|---|---|---|
| Core | 基类私有只读清单：`typeof(ICarrierService)`、`typeof(ITagService)`、`typeof(IIDService)`。 | 所有架构，不能移除或替换清单项。`IIDService` 是 ID 服务的注册契约，`IDService` 是默认实现。 |
| 应用、扩展 | 每个装配方用一份 C# 只读 Type 清单声明固定要求；例如应用通过 `GetAdditionalRequiredContracts()` 返回清单，启用扩展时显式合入该扩展的清单。 | 只影响使用该装配的架构；不扫描未启用模块，不改 Core 基线。 |
| 当前实例 | 在 `RegisterComponents()` 中调用 `Require<TContract>()`，补充代码清单无法预先确定的配置分支。 | 只影响当前实例；校验开始后不再追加。 |

架构在 `RegisterComponents()` 装配 Service、Model 和 Utility；该阶段只注册组件、声明要求或设置实例内配置，不注册全局资源。`RegisterCoreDefaults()` 显式安装三个默认服务及 `IDModel`、`BaseCarrierModel`、`BaseTagModel`、`MMCUtility`，全部走普通契约注册。Model 和 Utility 是所选实现的依赖，不是所有架构都必须装配的固定项。替换一项时逐项注册所选实现和所需依赖，不先装默认再覆盖；按注册键校验，不由对象实现的其他接口推断注册。

核心契约和公共数据类型在 `Assets/NexusFramework/API`，实现按 `Service`、`Model`、`Utility` 分层。架构、基础能力及生命周期入口留在根目录。同一职责的契约、值类型和事件就近归组，组件内部以 `#region` 导航；仅在有独立职责或需要共享实现时保留辅助类型。业务状态由对应服务通过 Model 管理，外部不通过 Model 直接修改内部索引；托管 Tag 的层级匹配由服务直接执行，祖先链保存在 Model。托管存读由 Base Carrier 提供，不进入所有实现的共同接口。

启动流程：`BeforeInit` → `RegisterComponents()` → 冻结注册表和必需清单 → 校验必需契约和组件依赖 → 校验和绑定域授权 → 普通组件 `Init` → 架构 `OnInit()` → `OnInitialized` → 标记就绪并发布 `AfterInit` → 工厂登记实例。装配期间同一注册键不得重复注册；冻结后拒绝新增或替换组件，也不能追加必需项。

组件可通过 `IComponentDependencies.RequiredContracts` 声明普通 Service、Model 或 Utility 依赖；诊断包含声明组件及缺失契约。依赖只校验注册是否存在，不排序，不保证依赖在另一个组件的 `Init` 时已就绪。架构 `OnInit()` 可以使用已完成 `Init` 的组件；`OnInitialized` 用于依赖架构 `OnInit()` 成果的最终准备，例如根据已填充的配置烘焙 Tag 层级。

校验失败时，不运行组件 `Init` 或架构 `OnInit`、`OnInitialized`，也不触发 `AfterInit`；工厂不登记并归还架构 ID。若校验通过后启动仍失败，清理已成功初始化的组件；失败组件自行清理部分初始化资源。架构钩子若有实例外的副作用，须在启动失败时撤销，不依赖尚未登记的架构走正常关闭流程。

正常关闭沿用 `BeforeShutdown` → `OnShutdown` → 普通组件 `Deinit` → 清空监听器 → `AfterShutdown` 的既有时序。三个服务的资源清理分别归自身，不保留架构专用 `Dispose` 或注册表清空分支。不新增运行时热替换。

## ID 域与回收

每架构一个 `IIDService`。默认 `IDService` 通过 `IDModel` 持有域内占用、键映射、发号游标与回收状态；不定义业务域名、不持有 Carrier 类型归属、Trait 或 Tag 挂载，也不依赖 GAS 或 Entities。通用类型标记 API 仍在，但 Carrier 不使用它记录实例类型。

- `IIdDomainConsumer` 声明精确域或 `/` 结尾的前缀、键规范和复用规则。装配时拒绝重叠声明，先把保留表交给选中的 `IIDService`，再向声明方绑定凭证；全部绑定完成后才允许写入。启动失败或关闭时撤销。仅使用已启用组件的声明，无权调用方可查询，但不能写入或抢占尚未开设的子域。
- 应用域默认按 `IdKey` 规范化、在本域后进先出复用。支持有键操作的域中，同键同 ID 可幂等绑定，冲突不覆盖；按键与按号回收均解除双向映射。无键发号不生成 Key，只能按号回收。启用共享游标的子域只接受无键发号，不接受按键发号或显式绑号。
- Base Carrier 声明 `carrier.type` 和实例域范围；Base Tag 声明 `core.tag`，GAS Tag 声明 `gas.tag`。实际装配的 Tag 实现决定域名与键策略；两种 Tag 域均使用普通文本键且不自动复用，GAS 继续显式绑定配置 Code。Tag 层级规则不进入 ID 服务。
- 沿用 [R011](../requirements/R011-identity-system.md#标识边界)：持久引用记录域和稳定键，不保存运行时 ID 作为身份；来源判重不纳入本设计。

## Carrier 实例按类型分域

每个已注册类型对应 `carrier.instance/<规范化 typeKey>`。注册先凭授权开设子域，再登记类型映射和本类型分区。原 `carrier.instance` 名称仍保留，不再发号，也不作为全局实例表。子域只共享本架构的**新号**游标，分别记录占用与回收，因此架构内存活的 `int` 句柄不重号，`0` 仍为无效，释放号只在原类型域复用。不同架构可以发出相同数字。

`BaseCarrierModel` 在类型分区保存实例、Trait 和反查，只用全局句柄到分区的路由服务裸句柄调用。按类型查询和计数只访问目标分区；跨类型 Trait 查询按各分区汇总。业务命名索引仍可跨类型。销毁先摘除路由、分区实例和 Trait 反查，再清理外部索引和 Tag，最后通知；失败不归还句柄，成功也须等通知和最外层批次或读档操作结束才归还原域。存档仍按 `typeKey` 和稳定引用键恢复，不写运行时句柄。

## Carrier 两种读写模式

`ICarrierService` 是装配契约，`ICarrier` 表达业务端读写能力。调用方可通过 `ReadMode` 查询当前模式，不能按单次查询切换模式。Trait 实例由 Carrier 服务创建、持有和销毁；`AddTrait` 接受 Trait 类型或创建描述，不接收调用方持有的可变 Trait 实例。同一载体上同类型 Trait 不得重复添加；重复操作失败，不覆盖原实例或重置其值。读结果不提供修改存储的能力：数值按值返回，其他可变数据按入口提供只读视图或脱离存储的副本。数值写入只通过 [MMC](#mmc-数值写入) 请求；创建、销毁、Trait 挂载与 Tag 写入仍是独立操作，不包装成数值公式。

| 模式 | 写入与读取 | 后端 |
|---|---|---|
| `Realtime` | 写入处理完即生效；成功返回后重读得到新值，不人为延后。 | `BaseCarrierService` 仅支持这一模式。 |
| `Snapshot` | 第 N 帧的同步查询只读第 N−1 帧发布的结果。没有出现在旧快照里的载体、Trait 或值，本帧查询按不存在处理。第 N 帧统一执行已受理的写入，第 N+1 帧才可查询结果；查询不等待写入，受理也不等于生效。 | R013 的 ECS 后端；R012 仅用可控帧的验证实现。 |

### 快照写入批次

提交可携带多个操作，同一帧也可多次提交。服务收集本帧已受理的写入，按操作类型分组排序后统一执行，不按提交时的混合顺序逐项生效。依赖关系至少保证先创建载体、再挂载新 Trait、再对新条目执行 MMC 写入；对新载体的 Tag 写入同样在创建之后执行。新载体可用待创建引用作为同帧后续写入的目标；该引用不能用于查询。创建失败时，以该引用为目标的操作失败，不落到其他载体上。

例如，第 N 帧受理创建载体、挂载 Trait 和修改该 Trait 数值。批次依次创建载体与 Trait 条目，再计算并写入最终值；第 N 帧查不到该值，第 N+1 帧直接读到最终值，不读到中间状态。成功事件只能在对应变更已可见后发出。其余类型之间的完整排序、同类型并发提交的定序和失效目标冲突处理由 R013 确定。R013 的同 tick 费用与冷却冲突仍走 GAS 内部执行路径，不使用上一帧的公开快照。

## MMC 数值写入

`MMCUtility` 以 `IMMCUtility` 注册，是 Core 的纯计算工具，不依赖 GAS 或 ECS，不获取可变 Carrier 引用，也不负责提交、回收或发事件。服务取当前值和提交的修改项，调用工具求值，再将最终结果写回。Carrier **只保存当前值**；「基础值」是本轮求值的起点，不是另一个持久字段。

| 顺序 | 阶段 | 行为 |
|---|---|---|
| 1 | 基础值覆盖 | 从当前值开始；有覆盖时改用覆盖值作为本轮起点。 |
| 2 | 基础值加减 | 在起点上加减。 |
| 3 | 乘除 | 对上一阶段结果乘除。 |
| 4 | 终值加减 | 在乘除结果上加减。 |
| 5 | 终值覆盖 | 有覆盖时直接替换前面算出的结果。 |

空阶段跳过。当前值 `100`，提交基础值 `+10` 和 `×2`，只保存最终结果 `220`；下一次未提供基础值覆盖时从 `220` 开始。同一阶段按列表顺序处理，多条覆盖取最后一条。Core 工具以 `double` 求值，拒绝除零、非有限值或中间溢出，不提交部分结果。Base 每次提交即时执行；快照模式对本帧同目标修改先分阶段再求值。生产快照的跨值取数版本仍由后端设计明确。

## 托管回归与 GAS 适配

- Base Carrier 保留类型注册、Trait 查询和索引行为；Trait 所有权和重复添加以共同契约为准。显式销毁先使实例不可查询、清理 Trait 反查与注册索引，再通过 `ITagService` 清理挂载，最后发布 `CarrierDestroyedEvent`；不把必需清理放在普通订阅者里。通知结束后才释放 ID，避免销毁回调创建新载体时拿到仍在通知中的句柄。
- Base Tag 保留精确与父级匹配、添加和移除事件；载体销毁清理挂载不新增逐条 Tag 移除事件。现有托管存读继续验证稳定键引用和静默恢复 Tag，不要求共同接口绑定托管 JSON 格式。
- GAS 在 `RegisterComponents()` 普通注册 `ICarrierService`、`IIDService`、配套 ID/Carrier Model 和 MMC；以 `ITagService` 注册 `EcsTagService`，不装配托管 Tag Model。`EcsTagService` 声明自己的 `gas.tag` 域。架构 `OnInit()` 填充应用配置，`OnInitialized` 保留 Tag 层级烘焙及 `gas.tag` 的配置 Code。保留原 World、实体映射、技能效果与销毁路径，不把现有 GAS 属性数据重写为通用 MMC。`TimerService.Init` 依赖 World 先就绪，R012 保留 GAS 中现有的 World → Timer 注册顺序作为暂行措施，不增加 Core 初始化顺序保证；该问题[单独记录](../issues/IS002-gas.md#计时器初始化依赖-world-就绪)。

## 公开 API 迁移

从 2.0.0 到 2.1.0 的变化见 [I002 迁移说明](../implementations/I002-core-service-composition.md#api-迁移与-core-示例)。以下对照 2.1.0 与 P002 未发布工作区；不代表已决定向外发布或提供兼容层。

| 2.1.0 入口 | P002 替代用法与有意变化 |
|---|---|
| `IIdService`（引用、实现或注册） | 改用 `NexusFramework.Identity.IIDService`；替代实现接收 `BindDomainReservations` 提供的保留表，使用 `TryGetWritePolicy` 校验写入，并实现 `TryOpenDomain` 与声明的发号规则。 |
| `UseTagIdDomain`、自定义 `IIdDomainConsumer`、直接调用 `BaseTagService.BindIdDomain` | 域由消费者以 `IdDomains` 声明，架构自动绑定；Base Tag 的绑定入口改为显式实现，不应由业务代码自行调用。 |
| 手工注册默认 ID、Carrier 或 Tag 服务 | 在 `RegisterComponents()` 同时注册对应 `IIDModel`／`ICarrierModel`／`ITagModel` 的默认实现；默认 Carrier 还依赖 `IMMCUtility`。`RegisterCoreDefaults()` 自动安装这些依赖。 |
| 静态 `CarrierMmc.TryEvaluate` | 用 `GetUtility<IMMCUtility>()` 求值，独立计算可直接使用 `MMCUtility`；写入仍用 Carrier 的 `ModifyValue`。 |
| 从 `carrier.instance` 查活或读取类型标记 | 用 `ICarrierService.IsCarrierValid` 与 `GetCarrierTypeId`。旧域不发号，已回收句柄不跨类型复用；现有 `int` 调用签名不变。`IIDService.TryGetTypeId` 和 `Allocate(..., typeId, ...)` 仍供支持类型标记的应用域使用，不是载体类型路由。 |
| 依赖 `CarrierOperationResult.CarrierId > 0` 判断成功 | 改读 `Success` 或 `Status`；集成基线由状态决定成功，`CarrierId` 不是成功标志。有延迟发布的后端应等待其批次回执完成后再消费结果或读取已发布状态；旧的 `Queued(int)` 仍可用于没有回执的实现。 |

文件搬迁不改 C# 命名空间或程序集；不引入存档格式变更，也不据此承诺旧档迁移。

## 交付与验证

现行源码入口见 [I003](../implementations/I003-core-service-composition-fix.md#nf-组件代码索引)，实际执行方法与结果见 [T006](../tests/T006-core-service-composition-fix.md#m4-verification)。Demo 启动、火球执行和关闭已复验；战斗数值差异仍见 [IS002](../issues/IS002-gas.md#demo-技能参数与输出不一致)，不是本次修复通过项。下表是验证目标，不等同于所有子项均已完成。

| 顺序 | 验证重点 |
|---|---|
| Core 装配 | 在不安装 GAS 和 Entities 的 Unity 工程，通过工厂显式启动默认组合；逐项缺省或替换服务，覆盖固定清单、条件追加和组件依赖。记录注册、组件 `Init`、架构 `OnInit` 和完成事件的顺序；缺项不得进入初始化，重复或冻结后的注册不得改变已选实现。对应 [AC-R012-01/04/05](../requirements/R012-core-service-composition.md#验收条件)。 |
| ID 与 Base 回归 | 验证双架构同名域隔离、绑定冲突、无键 ID 冲突、两种回收入口及保留域写入保护；销毁通知内重读 Trait、索引和 Tag，并创建新载体验证旧句柄不会提前复用。对应 [AC-R012-03/06/07](../requirements/R012-core-service-composition.md#验收条件)。 |
| 数值与快照契约 | 验证五阶段顺序、连续两次计算只保留当前值、重复挂载不覆盖、查询不回写。以乱序提交的多个操作验证快照按类型执行同帧创建、挂载和写值，本帧查不到新值，下一帧直接读到最终值。对应 [AC-R012-08](../requirements/R012-core-service-composition.md#ac-r012-08-读写可见性)。 |
| GAS 与迁移 | 在原 GAS World 跑角色创建、施法和既有清理路径；按 2.x 公开 API 逐项补齐迁移说明。对应 [AC-R012-09/10](../requirements/R012-core-service-composition.md#验收条件)。 |
