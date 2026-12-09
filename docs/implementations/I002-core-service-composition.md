# I002 Core 服务装配与 Carrier 读写实现

## 内容清单

最后编辑版本：2.1.0

| 内容 | 状态 | 依据 |
|---|---|---|
| [通用装配与生命周期](#通用装配与生命周期) | 已完成 | 2.1.0：容器冻结、生命周期回滚与工厂登记逻辑已落地。 |
| [ID 域与授权](#id-域与授权) | 已完成 | 2.1.0：统一占用、双入口回收及保留域授权已落地。 |
| [托管 Carrier、Trait 与 Tag](#托管-carriertrait-与-tag) | 正在进行 | 实时实现已落地；扩展 Trait 的隔离边界见正文。 |
| [Carrier 批处理](#carrier-批处理) | 已完成 | 2.1.0：批次契约与执行器已落地；不包含 ECS 快照后端。 |
| [GAS 与 Demo 接入](#gas-与-demo-接入) | 已完成 | 2.1.0：已迁移 GAS 装配、Tag Code 绑定和 Demo 服务调用。 |

## 范围

- NF.Core → 架构与消息 → Architecture、ArchitectureFactory、IOCContainer
- NF.Core → Identity 与 Tag → IDService、BaseTagService、TagRuntimeIndex
- NF.Core → Carrier、Trait 与索引 → BaseCarrierService、ICarrier、CarrierBatchExecutor、CarrierMmc
- NF.GAS → 架构与 ECS 调度 → GASArchitecture、WorldService
- NF.GAS → Carrier、Tag 与桥接 → GASEntityMapModel、EcsTagService

对应 [D015](../designs/D015-core-service-composition.md) / [R012](../requirements/R012-core-service-composition.md)。本页记录 `2.1.0` 的实际实现，不覆盖 [R013](../requirements/R013-ecs-carrier-extension.md)。

## 通用装配与生命周期

[Framework.cs](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/Framework.cs) 定义组件权限、状态及依赖声明；[FrameworkArchitecture.cs](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/FrameworkArchitecture.cs) 实现容器、注册阶段和生命周期；[ArchitectureFactory.cs](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/ArchitectureFactory.cs) 管理架构 ID 和已登记实例。原 Carrier、Tag、ID 的预装、专用 getter、Tag 工厂及架构事件转接不再用于启动或关闭。

| 环节 | 目前的行为 |
|---|---|
| 收集与冻结 | `RegisterComponents()` 是唯一可追加 Service、Model、Utility 的阶段。`RegisterCoreDefaults()` 显式注册三项普通服务。校验按注册键匹配，不根据对象实现接口推断注册；重复键、晚注册失败，不覆盖原对象。固定基线与实例的 `Require<T>()`、`GetAdditionalRequiredContracts()` 合并，另外校验已装配对象声明的 `IComponentDependencies`。 |
| 启动 | 校验通过后绑定组件归属和保留域写权，再执行组件 `Init` → 架构 `OnInit` → `OnInitialized`。组件按记录的注册顺序遍历，但依赖声明只校验存在，不排序、不保证在其他组件的 `Init` 中可用。同一对象多个键只初始化一次，以实际成功列表而非可改的 `Initialized` 属性管理生命周期。`AfterInit` 回调内架构已就绪，此时工厂尚未登记。 |
| 失败 | 缺项不进入组件或架构初始化。启动失败先撤销 `OnStartupRollback` 登记的操作，再逆序清理成功初始化的组件；失败组件自己收尾，已绑定但尚未启动的组件也会解除归属。回滚失败保留原始错误与清理错误，隔离工厂 ID，不让另一实例立即复用。 |
| 关闭 | 保留 `BeforeShutdown` → 架构 `OnShutdown` → 组件 `Deinit` → 清监听器 → `AfterShutdown` 的正常时序。回调中递归启动、暂停、恢复或关闭不重复触发状态转换；工厂重入也不能提前移表还号。`Reset` 执行其他实例的清理后报告汇总错误，不回收未清理成功的 ID。终止实例不重启，需创建新实例。 |

`Framework.cs` 中注册 Carrier 类型的扩展改由 `ICanCreateCarrier` 提供；注册、注销、取得可变索引改由 `ICanManageCarrierTrait` 提供。只读扩展不再暴露这些入口；通用 `GetService<T>()` 和 `IBelongToArchitecture` 的边界不变，这不是同进程权限沙箱。

## ID 域与授权

[IDService.cs](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/Identity/IDService.cs) 在每个架构内保存域状态。每域用一个稀疏记录表表示键、ID 占用及可选类型标记，键表只负责反查；同域按键分配、显式绑定和无键发号共用占用记录。显式绑定 `int.MaxValue` 不需要扩容到该索引，也不推进连续发号游标。映射冲突不覆盖，同键同 ID 幂等；按 ID 或 Key 回收都会移除相应的正反索引。

| 域 | 写入者与回收 |
|---|---|
| `carrier.type` | 选定的 Carrier 服务。类型键归该域，不自动复用释放的 ID。 |
| `carrier.instance` | 选定的 Carrier 服务。可记录类型 ID；确认清理且通知返回后才允许后进先出复用。 |
| `core.tag` / `gas.tag` | 选定的 Tag 服务按装配所选域写入，域内不自动复用；GAS 显式绑定配置 Code。 |
| 应用域 | 通过 `IIdService` 发号、绑定与回收，默认后进先出复用。 |

`IdDomainAccess` 绑定到本次装配实际选中的 `IIdService` 实例和域，由架构注入已注册的 `IIdDomainConsumer`，清理结束后撤销。业务可公开查询保留域，不能凭域名发号、绑定或回收，也不能借直接调用默认 `IDService.Deinit()` 清空活跃架构的映射。关闭后的默认服务引用不能继续发号。原 `KeyIndex`、`IdAllocator`、`TypedAllocator`、`IdRegistry` 仍是可单独使用的原语，不再作为架构共享服务或向业务暴露保留域的存储。默认实现不承诺跨线程并发读写。

## 托管 Carrier、Trait 与 Tag

- [BaseCarrierService](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierManager.cs) 负责实例、Trait、类型和反查索引。销毁先让实例不可读、摘除 Trait/类型反查，再在锁外清理注册索引和 Tag，最后广播 `CarrierDestroyedEvent`。发现索引清理异常时，仍尝试其他索引和 Tag 并保留销毁通知，但不回收可能有残留引用的句柄。处于实时批次时，将销毁释放延至最外层提交退出，避免同步监听器新建的实例被同一次提交误当成原目标。
- `AddTrait(id, type, serializedData)` 接受类型和可选 JSON 创建描述，服务自行分配对象；同型重复挂载失败，不覆盖原值。存在性用 `HasTrait`，数值热路径用 `TryGetValue`；`GetTrait`、`GetAllTraits` 是基于序列化表示的冷读副本，不应作为回写接口，也不承诺保留未序列化的字段。直接修改冷读副本中的值不回写；对于 `UnityEngine.Object` 引用，JSON 往返不代表引用目标也被克隆，不应将可变 Unity 对象当作隔离的 Trait 值。`ScriptableObject` 冷读副本会分配 Unity 对象，使用方应处理其生命周期。自定义 Trait 的序列化和数值钩子不应在回调里反入同一载体的结构修改。
- [CarrierMmc](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierMmc.cs) 是纯计算。`ModifyValue` 从 `ICarrierNumericTrait` 取当前 `double`，按基础覆盖、基础加减、乘除、终值加减、终值覆盖求值；阶段内按请求顺序，覆盖取最后一条。拒绝非法操作、除零、非有限值及中间溢出，不写部分结果。无额外持久基础值；两次调用之间只保存上次结果。
- 托管存读只在 `BaseCarrierService`，不进入所有后端必须实现的 `ICarrier`。`IIdRefTrait` 在脱离存储的副本上转换稳定键，读档通过 `IIdService` 将 `domain + key` 解析成目标架构 ID；Tag 静默恢复，不逐条广播。本次未引入旧档迁移机制。
- [BaseTagService](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierTagService.cs) 管理挂载与反查，[TagRuntimeIndex](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/TagRuntimeIndex.cs) 缓存规范化路径的祖先链。隐式祖先也能进行父级匹配；单项及批量谓词对非法键按不匹配处理。仅否定条件的反查沿用曾成功挂载过 Tag 的存活载体候选集；销毁不额外发逐条移除事件。

## Carrier 批处理

[CarrierBatch.cs](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/DataCarrier/CarrierBatch.cs) 提供 `CarrierOperation`、`CarrierPendingReference`、`CarrierBatchResult` 和共同执行器。收集的操作按「创建 → 挂载 Trait → 改值 → 加 Tag → 销毁」执行，同类按输入顺序；逐项结果仍按提交顺序。待创建引用不充当 ID：实时在本次提交解析，快照在本帧解析；创建失败、引用重复或跨帧使用不会凭引用写到其他载体。批次不是跨操作事务。

Base 只实现 `Realtime`，提交返回后即可读取已成功写入的结果。共同执行器可合并对同一字段的修改并一次求值；它不负责跨帧收集、发布快照或派发发布事件。生产 ECS 快照后端不在本次实现范围内。

## GAS 与 Demo 接入

[GASArchitecture](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/GASArchitecture.cs) 通过 `RegisterComponents` 注册 `IDService`、`BaseCarrierService` 及 `EcsTagService`，没有先安装再覆盖 Tag。应用配置在组件初始化后填充；`OnInitialized` 接好 [GASEntityMapModel](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/Models/GASEntityMapModel.cs) 的索引，再由 [EcsTagService](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/Services/EcsTagService.cs) 用限域授权绑定 Code 并烘焙。Tag 的 ECS 原生资源仍随 World 清理，现有 ASC、战斗数值与技能执行路径不切到 Core MMC 或快照。

两个 `CreateGASCarrier` 重载遇无效类型返回 `0`，不留下 ECS 实体。通用销毁（含批次）拒绝已绑定 GAS ASC，防止只丢映射而遗留实体；调用 `DestroyGASCarrier` 仍走原先解绑和本体清理。保留 World → Timer 注册顺序作为当前实现行为，不增加 Core 初始化排序保证；计时器依赖及 ASC 附属实体级联仍由 [IS002](../issues/IS002-gas.md) 跟踪。

## API 迁移与 Core 示例

| 2.0.0 调用 | 2.1.0 替代入口与变化 |
|---|---|
| `GetCarrierManager()` / `GetTagService()` / `GetIdRegistry()` | `GetService<ICarrierService>()` / `GetService<ITagService>()` / `GetService<IIdService>()`；应用域仍可写，框架保留域公开只读。 |
| 架构构造时预装；`CreateTagService()`、`SetTagService()`、`SetEventCallback()` | 在 `RegisterComponents()` 显式选默认组合或逐项注册。不要先装默认再覆盖；迁移业务事件订阅到架构事件总线，用架构关闭管理组件的生命周期。 |
| `OnInit()` 中注册、同键覆盖、运行时注册 | 将注册前移到 `RegisterComponents()`，把依赖组件就绪的配置填充留在 `OnInit()`。依赖全部配置的准备工作放在 `OnInitialized()`。 |
| `CarrierManager` / `ICarrierManager`；`CreateCarrier(..., ulong)` | 使用所注册的 `ICarrierService`；实时创建返回框架发放的 `int`。快照批次用 `CarrierPendingReference` 表示同帧目标，不用虚构 ID。 |
| `AddTrait(id, trait)`、重复挂载覆盖、改查询对象 | `AddTrait<T>(id)` 或传类型和不可变创建描述；同型重复失败。持续数值修改用 `ModifyValue`，读当前值用 `TryGetValue`。 |
| `ICanGetCarrier` 的类型与索引写入口 | 类型注册用 `ICanCreateCarrier`；注册、注销及取得可变索引改用 `ICanManageCarrierTrait`。读角色保留类型、Trait 和标签查询。 |
| 共同接口上的 JSON 存读、直接销毁 GAS ASC | JSON 存读在 `BaseCarrierService`；绑定了 ASC 的实例使用 `DestroyGASCarrier`，不能经通用批次绕过。 |

```csharp
using NexusFramework;
using NexusFramework.DataCarrier;

public sealed class ExampleArchitecture : Architecture
{
    public ExampleArchitecture(byte id) : base(id) { }
    public override string ArchitectureType => "example.game";
    protected override void RegisterComponents() => RegisterCoreDefaults();
}
```

宿主先用 `ArchitectureFactory.RegisterArchitecture<ExampleArchitecture>("example.game")` 注册架构类型，再用 `CreateArchitecture("example.game")` 创建；检查返回值不为 `null` 后，用 `GetService<ICarrierService>()` 创建 `example:player`，挂载 Trait，再用 `GetService<ITagService>()` 添加 `entity.player`。退出时用工厂的 `DestroyArchitecture(architecture.ArchitectureId)` 释放实例，不把工厂 ID 或载体 ID 当持久键。

仓库内 Core、GAS 与 Demo 已改用普通服务，没有恢复旧 getter 兼容壳。Core 的 [UPM 清单](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/Assets/NexusFramework/package.json) 显式声明内置依赖 `com.unity.modules.jsonserialize@1.0.0`，供 Trait 与托管存档中的 `JsonUtility` 使用。
