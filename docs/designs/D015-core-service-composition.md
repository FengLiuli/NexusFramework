# D015 内核服务装配、标识与 Carrier 读写

## 内容清单

最后编辑版本：2.1.0

| 内容 | 状态 | 依据 |
|---|---|---|
| [装配与生命周期](#装配与生命周期) | 正在进行 | 已确定清单优先和依赖校验边界；API 为初稿。 |
| [ID 域与回收](#id-域与回收) | 正在进行 | 已确定统一发号和双入口回收；原语复用方式待验证。 |
| [Carrier 两种读写模式](#carrier-两种读写模式) | 正在进行 | 已确定实时与上一帧快照的可见性；ECS 后端不在本轮。 |
| [MMC 数值写入](#mmc-数值写入) | 正在进行 | 已确定五阶段顺序和单一当前值；数值边界为初稿。 |
| [托管回归与 GAS 适配](#托管回归与-gas-适配) | 正在进行 | 已圈定迁移范围，尚未实现或验证。 |

## 范围

- NF.Core → 架构与消息
- NF.Core → Carrier、Trait 与索引
- NF.Core → Identity 与 Tag
- NF.GAS → 架构与 ECS 调度
- NF.GAS → Carrier、Tag 与桥接

本文描述 [R012](../requirements/R012-core-service-composition.md) 在 `2.1.0` 的方案。[D010](D010-core-runtime.md) 和 [D011](D011-gas-runtime.md) 记录 2.0.0 基线。R012 交付 Core 共同契约、Base 实现和现有 GAS 适配；通用 ECS 快照后端、GAS 权威数据迁移、ASC 级联与旧档迁移不在本轮。快照契约在 R012 用验证实现检验，不等待 [R013](../requirements/R013-ecs-carrier-extension.md)。下列新 API 名称为设计草案。

## 装配与生命周期

| 谁声明 | 建议形式 | 生效范围 |
|---|---|---|
| Core | 基类私有只读清单：`typeof(ICarrierService)`、`typeof(ITagService)`、`typeof(IIdService)`。 | 所有架构，不能移除或替换清单项。`IIdService` 是 ID 服务的注册契约，`IDService` 是默认实现。 |
| 应用、扩展 | 每个装配方用一份 C# 只读 Type 清单声明固定要求；例如应用通过 `GetAdditionalRequiredContracts()` 返回清单，启用扩展时显式合入该扩展的清单。 | 只影响使用该装配的架构；不扫描未启用模块，不改 Core 基线。 |
| 当前实例 | 在 `RegisterComponents()` 中调用 `Require<TContract>()`，补充代码清单无法预先确定的配置分支。 | 只影响当前实例；校验开始后不再追加。 |

架构通过新的 `RegisterComponents()` 钩子装配 Service、Model 和 Utility；该阶段只注册组件、声明要求或设置实例内配置，不注册全局资源。默认组合由应用在此显式选用 `RegisterCoreDefaults()`；该入口只是三次普通契约注册。替换一项时，装配方逐项注册所选实现，不先注册整套默认再覆盖。默认组合、追加要求和注册具体实现是独立操作；按注册键校验，不因同一对象实现了接口就推断它已按接口注册。

启动流程：`BeforeInit` → `RegisterComponents()` → 冻结注册表和必需清单 → 校验必需契约和组件依赖 → 普通组件 `Init` → 架构 `OnInit()` → `OnInitialized` → 标记就绪并发布 `AfterInit` → 工厂登记实例。装配期间同一注册键不得重复注册；冻结后拒绝新增或替换组件，也不能追加必需项。

组件可通过 `IComponentDependencies.RequiredContracts` 声明普通 Service、Model 或 Utility 依赖；诊断包含声明组件及缺失契约。依赖只校验注册是否存在，不排序，不保证依赖在另一个组件的 `Init` 时已就绪。架构 `OnInit()` 可以使用已完成 `Init` 的组件；`OnInitialized` 用于依赖架构 `OnInit()` 成果的最终准备，例如根据已填充的配置烘焙 Tag 层级。

校验失败时，不运行组件 `Init` 或架构 `OnInit`、`OnInitialized`，也不触发 `AfterInit`；工厂不登记并归还架构 ID。若校验通过后启动仍失败，清理已成功初始化的组件；失败组件自行清理部分初始化资源。架构钩子若有实例外的副作用，须在启动失败时撤销，不依赖尚未登记的架构走正常关闭流程。

正常关闭沿用 `BeforeShutdown` → `OnShutdown` → 普通组件 `Deinit` → 清空监听器 → `AfterShutdown` 的既有时序。三个服务的资源清理分别归自身，不保留架构专用 `Dispose` 或注册表清空分支。不新增运行时热替换。

## ID 域与回收

每架构一个 `IIdService` 实例。`carrier.type` 保存类型键映射，`carrier.instance` 发放运行时句柄并可附带类型 ID，`core.tag` 用于归一化后的层级标签键，`gas.tag` 保留显式配置 Code。ID 服务只拥有域、映射、占用与类型标记；Trait、实例数据和标签挂载关系仍由各业务服务持有。

- 同域的按键分配、显式绑定和无键分配共享占用规则。已存活的无键 ID 不能被显式映射占用；同键同 ID 可幂等成功，同键不同 ID 或同 ID 不同键拒绝且不改原记录。无键分配不生成 Key。
- 框架保留域只能由所属服务写入：Carrier 服务拥有 `carrier.type` 和 `carrier.instance`，对应的 Tag 服务拥有 `core.tag` 或 `gas.tag`。普通调用方可查询，但不能通过 `IIdService` 为这些域发号、绑定或回收；域名本身不是写权限。应用和扩展可为自有域定义写入规则。
- `Release(domain, id)` 与 `Release(domain, key)` 定位同一条记录。对有键记录，两种入口都解除正反映射并按域策略释放占用；无键记录只能按 ID 释放。无效或重复释放失败；只有允许复用的域才重新发放被释放的 ID，固定 Code 不因此改号。所属服务不得回收仍有业务引用的 ID；Carrier 实例的句柄必须等清理和销毁通知结束才归还。
- 优先复用 `KeyIndex`、`IdAllocator`、`TypedAllocator` 现有的索引和发号能力；现有 `IdRegistry` 的同名域只能容纳一种原语，不能把两套独立占用状态直接并成一个公共域。共同契约不暴露可绕过域检查的底层可变原语。
- 沿用 [R011](../requirements/R011-identity-system.md#标识边界)：持久引用记录域和稳定键，不保存运行时 ID 作为身份；来源判重不纳入本设计。

## Carrier 两种读写模式

`ICarrierService` 是装配契约，`ICarrier` 表达业务端读写能力。调用方可查询当前模式（拟用 `ReadMode`），不能按单次查询切换模式。Trait 实例由 Carrier 服务创建、持有和销毁；`AddTrait` 接受 Trait 类型或创建描述，不接收调用方持有的可变 Trait 实例。同一载体上同类型 Trait 不得重复添加；重复操作失败，不覆盖原实例或重置其值。读结果不提供修改存储的能力：数值按值返回，其他可变数据按入口提供只读视图或脱离存储的副本。数值写入只通过 [MMC](#mmc-数值写入) 请求；创建、销毁、Trait 挂载与 Tag 写入仍是独立操作，不包装成数值公式。

| 模式 | 写入与读取 | 后端 |
|---|---|---|
| `Realtime` | 写入处理完即生效；成功返回后重读得到新值，不人为延后。 | `BaseCarrierService` 仅支持这一模式。 |
| `Snapshot` | 第 N 帧的同步查询只读第 N−1 帧发布的结果。没有出现在旧快照里的载体、Trait 或值，本帧查询按不存在处理。第 N 帧统一执行已受理的写入，第 N+1 帧才可查询结果；查询不等待写入，受理也不等于生效。 | R013 的 ECS 后端；R012 仅用可控帧的验证实现。 |

### 快照写入批次

提交可携带多个操作，同一帧也可多次提交。服务收集本帧已受理的写入，按操作类型分组排序后统一执行，不按提交时的混合顺序逐项生效。依赖关系至少保证先创建载体、再挂载新 Trait、再对新条目执行 MMC 写入；对新载体的 Tag 写入同样在创建之后执行。新载体可用待创建引用作为同帧后续写入的目标；该引用不能用于查询。创建失败时，以该引用为目标的操作失败，不落到其他载体上。

例如，第 N 帧受理创建载体、挂载 Trait 和修改该 Trait 数值。批次依次创建载体与 Trait 条目，再计算并写入最终值；第 N 帧查不到该值，第 N+1 帧直接读到最终值，不读到中间状态。成功事件只能在对应变更已可见后发出。其余类型之间的完整排序、同类型并发提交的定序和失效目标冲突处理由 R013 确定。R013 的同 tick 费用与冷却冲突仍走 GAS 内部执行路径，不使用上一帧的公开快照。

## MMC 数值写入

MMC 是 Core 的纯计算工具，不依赖 GAS 或 ECS，不获取可变 Carrier 引用，也不负责提交、回收或发事件。服务取当前值和提交的修改项，调用工具求值，再将最终结果写回。Carrier **只保存当前值**；「基础值」是本轮求值的起点，不是另一个持久字段。

| 顺序 | 阶段 | 行为 |
|---|---|---|
| 1 | 基础值覆盖 | 从当前值开始；有覆盖时改用覆盖值作为本轮起点。 |
| 2 | 基础值加减 | 在起点上加减。 |
| 3 | 乘除 | 对上一阶段结果乘除。 |
| 4 | 终值加减 | 在乘除结果上加减。 |
| 5 | 终值覆盖 | 有覆盖时直接替换前面算出的结果。 |

空阶段跳过。当前值 `100`，提交基础值 `+10` 和 `×2`，只保存最终结果 `220`；下一次未提供基础值覆盖时从 `220` 开始。初稿拟在同一阶段按稳定的受理顺序处理，多条覆盖取最后一条；除零或不合法的数值输入应拒绝，不提交部分计算结果。Base 每次提交即时执行；快照模式对本帧同目标修改先分阶段再求值。数值精度、溢出策略和快照下跨值取数的版本由相应后端设计明确。

## 托管回归与 GAS 适配

- Base Carrier 保留类型注册、Trait 查询和索引行为；Trait 所有权和重复添加以共同契约为准。显式销毁先使实例不可查询、清理 Trait 反查与注册索引，再通过 `ITagService` 清理挂载，最后发布 `CarrierDestroyedEvent`；不把必需清理放在普通订阅者里。通知结束后才释放 ID，避免销毁回调创建新载体时拿到仍在通知中的句柄。
- Base Tag 保留精确与父级匹配、添加和移除事件；载体销毁清理挂载不新增逐条 Tag 移除事件。现有托管存读继续验证稳定键引用和静默恢复 Tag，不要求共同接口绑定托管 JSON 格式。
- GAS 在 `RegisterComponents()` 普通注册 `ICarrierService`、`IIdService` 和现有 `EcsTagService`（以 `ITagService` 注册）；不注册后再替换 Base Tag。架构 `OnInit()` 填充应用配置，`OnInitialized` 保留 Tag 层级烘焙及 `gas.tag` 的配置 Code。保留原 World、实体映射、技能效果与销毁路径，不把现有 GAS 属性数据重写为通用 MMC。`TimerService.Init` 依赖 World 先就绪，R012 保留 GAS 中现有的 World → Timer 注册顺序作为暂行措施，不增加 Core 初始化顺序保证；该问题[单独记录](../issues/IS002-gas.md#计时器初始化依赖-world-就绪)。

| 2.x 入口 | 迁移方向 |
|---|---|
| `GetCarrierManager()`、`GetTagService()`、`GetIdRegistry()` | 通过 `GetService<TContract>()` 查找对应契约；业务代码不得直接写框架保留的 ID 域。 |
| `CreateTagService()`、专用回调注入、架构中的默认预装 | 在 `RegisterComponents()` 普通注册；事件与实例清理由服务协作完成。 |
| 在 `OnInit()` 注册组件、同键覆盖或启动后注册 | 注册移至 `RegisterComponents()`，只注册最终选定的实现；`OnInit()` 在组件 `Init` 之后运行，不再允许注册。 |
| 指定 `ulong` 的载体创建重载 | 实时模式使用普通创建并接受服务发出的运行时 ID；快照模式可用待创建引用提交同帧后续写入。稳定键由对应业务持有，旧重载本就不使用传入 ID。 |
| 传入可变 Trait、重复 `AddTrait` 或修改查询返回的数值 | 由服务据类型或描述创建 Trait；重复添加失败，不覆盖原实例。数值变更只提交 MMC 修改项。 |
| 通过 Carrier 管理器存取托管 JSON | 迁到 Base 的存读入口，不作为所有后端必选能力；不据此承诺旧档迁移。 |

## 交付与验证

工作区的实现入口和相对设计的调整见 [I002](../implementations/I002-core-service-composition.md)。下表描述验证目标；实际执行方法和结果见 [T005 的 D015 验证记录](../tests/T005-project-verification.md#d015-验证记录)。

| 顺序 | 验证重点 |
|---|---|
| Core 装配 | 在不安装 GAS 和 Entities 的 Unity 工程，通过工厂显式启动默认组合；逐项缺省或替换服务，覆盖固定清单、条件追加和组件依赖。记录注册、组件 `Init`、架构 `OnInit` 和完成事件的顺序；缺项不得进入初始化，重复或冻结后的注册不得改变已选实现。对应 [AC-R012-01/04/05](../requirements/R012-core-service-composition.md#验收条件)。 |
| ID 与 Base 回归 | 验证双架构同名域隔离、绑定冲突、无键 ID 冲突、两种回收入口及保留域写入保护；销毁通知内重读 Trait、索引和 Tag，并创建新载体验证旧句柄不会提前复用。对应 [AC-R012-03/06/07](../requirements/R012-core-service-composition.md#验收条件)。 |
| 数值与快照契约 | 验证五阶段顺序、连续两次计算只保留当前值、重复挂载不覆盖、查询不回写。以乱序提交的多个操作验证快照按类型执行同帧创建、挂载和写值，本帧查不到新值，下一帧直接读到最终值。对应 [AC-R012-08](../requirements/R012-core-service-composition.md#ac-r012-08-读写可见性)。 |
| GAS 与迁移 | 在原 GAS World 跑角色创建、施法和既有清理路径；按 2.x 公开 API 逐项补齐迁移说明。对应 [AC-R012-09/10](../requirements/R012-core-service-composition.md#验收条件)。 |
