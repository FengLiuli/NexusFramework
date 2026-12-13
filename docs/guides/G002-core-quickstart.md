# G002 NexusFramework Core 使用指南

本指南适用于发布标签 `core-v2.2.0`；不要混用旧版示例。

## 内容清单

最后编辑版本：2.2.0

| 内容 | 状态 | 依据 |
|---|---|---|
| [启动架构与组织业务](#启动架构与组织业务) | 正在进行 | 当前源码已核对；[独立宿主冒烟](../tests/T006-core-service-composition-fix.md#m4-verification)为既有证据，不是本页示例的运行记录。 |
| [消息与 UI 刷新](#通过命令修改用查询读取用事件通知) | 已完成 | 未发布工作区：[T008](../tests/T008-developer-guides.md)验证命令、查询、首次渲染、更新和解绑；未接场景控件。 |
| [载体、标签、索引与数值](#用-carrier-和-trait-管理多实例状态) | 正在进行 | [T008](../tests/T008-developer-guides.md)执行创建、Tag 与数值；索引示例仅核对源码和现有测试。 |
| [标识与存档](#区分稳定键和运行时-id) | 正在进行 | [T008](../tests/T008-developer-guides.md)通过单载体 JSON 往返；未执行批量存档与 Identity 扩展示例。 |
| [实时与快照选型](#选择实时或快照读写) | 正在进行 | 已核对共同契约；快照接入及测试参考 G005。 |

## 前置条件

本文面向在 Unity 工程中使用 NF 的开发者。Core 不依赖 GAS 或 Entities，包名为 `com.nexusframework.core`；Unity 要求、安装方式和兼容组合见 [G001 安装指南](G001-install-and-release.md#install)。自有 `.asmdef` 引用 `NexusFramework`。下文链接的 `Assets/Demo` 与 `Assets/Tests` 是**仓库**里的参考，不随 UPM 包安装。

| 你使用的版本 | 怎样阅读本文 |
|---|---|
| Core `2.2.0` | 下文示例与 `core-v2.2.0` 的公开 API 对应。 |
| 独立 Core `2.1.1`，或和 GAS `2.1.0` 搭配的 Core `2.1.0` | 从 [G006 发布版 Core](G006-released-packages.md#released-core)进入，按其中标出的共享章节和差异查阅。发布包使用 `IIdService`，不使用工作区的 `IIDService` 和生命周期协调接口。 |
| 从 `2.0.0` 升级 | 先读 [2.0.0 → 2.1.0 迁移说明](../implementations/I002-core-service-composition.md#api-迁移与-core-示例)：旧的专用管理器 getter、指定数字 ID 的 Carrier 创建方式等不能沿用。 |

## 启动架构与组织业务

先决定谁拥有状态和生命周期，再登记组件：

| 需求 | 放在哪里 |
|---|---|
| 同一个游戏会话里只需要一份的状态，例如总分或选中的玩家 | 架构内的 `IModel`（通常继承 `AbstractModel`）；如果需要 ScriptableObject，继承 `AbstractModelSO`，每个架构创建自己的实例并由宿主管理其 Unity 对象生命周期。 |
| 每件物品、每个单位各有一份数据 | 用 Carrier 承载实例，用 Trait 描述其数据。Model 可持有指向这些实例的运行时映射，两者不是替代关系。 |
| 用例规则、跨组件协作、业务事件 | 用 `IService`（通常继承 `AbstractService`）；在此集中维护状态变更、派生索引和清理。 |
| 无需架构所有者的通用计算或适配 | 注册 `IUtility`，实现 `ICanInit` 的 `Initialized`、`Init`、`Deinit`。 |
| Unity 输入和显示 | `MonoBehaviour` 等宿主持有架构引用；可实现 `IController` 使用扩展方法，但不会因此被自动注入，宿主仍负责设置引用和释放订阅。 |

**直接拥有一个架构。** 把下例放进 `CoreQuickStart.cs`，将 `CoreQuickStart` 挂到启用的场景对象。运行时 Console 应打印 `Player created: True` 和 `Has player tag: True`。不需要 GAS，也不需要在 `Update` 中驱动 Core。

```csharp
using NexusFramework;
using NexusFramework.DataCarrier;
using UnityEngine;

// 架构是一次游戏会话的所有者；服务、载体和事件都属于这个实例。
public sealed class PlayerArchitecture : Architecture
{
    // 这是工厂登记架构类型的键，不是载体类型，也不是架构实例编号。
    public const string TypeKey = "Example.Player";
    public override string ArchitectureType => TypeKey;

    // 无参入口供场景手动构造；接收 byte 的入口供工厂传入它分配的实例号。
    public PlayerArchitecture() { }
    public PlayerArchitecture(byte instanceId) : base(instanceId) { }

    // 只登记默认实时 Core 组件，不引入 ECS；Initialize 会统一初始化这些组件。
    protected override void RegisterComponents() => RegisterCoreDefaults();
}

public sealed class CoreQuickStart : MonoBehaviour
{
    private PlayerArchitecture architecture;

    private void Awake()
    {
        // 这个 MonoBehaviour 手动拥有架构，因此必须先 Initialize，再调用服务。
        var owner = new PlayerArchitecture();
        owner.Initialize();
        architecture = owner;

        // 按注册的接口取服务；不要另建一个 Carrier 或 Tag 服务来操作同一会话。
        var carriers = owner.GetService<ICarrierService>();
        var tags = owner.GetService<ITagService>();
        // 用命名空间化的类型键创建实例。返回的是本会话可复用的运行时句柄，0 表示失败。
        var player = carriers.CreateCarrier("example:player");
        if (player == 0)
        {
            Debug.LogError("Could not create the player.");
            return;
        }

        // 默认 Core 后端写完即可读，无需等待下一帧；entity.player 是标签，不是类型键。
        tags.AddTag(player, "entity.player");
        Debug.Log($"Player created: {carriers.IsCarrierValid(player)}");
        Debug.Log($"Has player tag: {tags.HasTag(player, "entity.player")}");
    }

    private void OnDestroy()
    {
        // 退出场景时先断开脚本对会话的引用，再由它释放手动创建的架构。
        var owner = architecture;
        architecture = null;
        owner?.Dispose();
    }
}
```

**由工厂管理多个实例。** 改用下面的路线，不要在同一个实例上再手动 `Initialize` 或用 `Dispose` 代替工厂销毁。子类必须提供公开的 `(byte instanceId)` 构造器；工厂成功返回前已完成启动，失败记录日志并返回 `null`。

```csharp
// 在工厂登记类型与构造方式；这里的键对应 PlayerArchitecture 的公开 byte 构造器。
ArchitectureFactory.RegisterArchitecture<PlayerArchitecture>(PlayerArchitecture.TypeKey);
// 成功时返回的架构已启动，不要再调用 Initialize；null 代表创建失败。
var session = ArchitectureFactory.CreateArchitecture(PlayerArchitecture.TypeKey);
if (session != null)
{
    // 进入会话后保存架构引用；这里演示会话结束时由同一工厂销毁。
    ArchitectureFactory.DestroyArchitecture(session.ArchitectureId);
}
```

工厂自动分配 `1..255`；如宿主需要固定 ID，创建时传 `instanceId: 0` 等未占用值。同一字节 ID 不能同时用于两实例；`ReserveId` 或 `TryAllocateId` 已占用的槽位不能直接传给创建方法，可用 `ReleaseId` 释放未被实例或进行中创建占用的保留。通过 `GetArchitecture(id)` / `GetArchitecture<T>(id)` 定位实例；`GetArchitecture<T>()` 只取第一个匹配项，不适合区分多个同类会话。`GetAllArchitectures()`、`GetArchitecturesByType<T>()` 可用于诊断；`Reset()` 会关闭工厂管理的实例、清空类型登记并报告清理错误，不应用作普通场景对象的清理。直接 `new` 的实例不在工厂表里。`Architecture.ParentArchitecture` 是宿主可配置的引用；不会级联查找服务、转发事件或关闭子架构。

### 注册、启动与关闭顺序

1. 在 `RegisterComponents()` 调用 `RegisterCoreDefaults()` 并以 `RegisterModel<T>()`、`RegisterService<T>()`、`RegisterUtility<T>()` 登记业务组件。注册和查找用**同一个契约类型**；容器不会自动按所实现的接口注册，缺项读取返回 `null`。同一对象可登记于多个契约，但只初始化一次；不要在不同架构间共享带 `Architecture` 所有者的组件实例。
2. 架构冻结注册，检查自身固定要求 `IIDService`、`ICarrierService`、`ITagService` 和业务依赖，再绑定组件所有者及 ID 域。用 `IComponentDependencies.RequiredContracts` 声明组件需要的契约；架构用 `GetAdditionalRequiredContracts()` 声明固定要求，或在 `RegisterComponents()` 里用 `Require<TContract>()` 追加当前组合的要求。重复注册、缺少必需契约、启动后注册或域声明冲突会失败，不支持热替换。
3. 组件按登记顺序 `Init`，然后才执行架构 `OnInit()`、`OnInitialized()`，标记 `Initialized` 并发 `ArchitectureAfterInitEvent`。依赖声明**不排序**；跨组件启动逻辑放在架构 `OnInit`，依赖其成果的准备放在 `OnInitialized`。直接构造的宿主可在 `Initialize` 前监听 `ArchitectureBeforeInitEvent`；工厂是在 `AfterInit` 之后登记实例，不要在该事件里通过工厂找正在启动的本实例。
4. 组件 `Init` 抛错时，自行清理该组件已取得的资源；框架只逆序清理成功初始化的组件。架构钩子取得实例外资源后可用 `OnStartupRollback(Action)` 追加失败时的补偿（后进先出，仅启动失败运行）；正常关闭另在 `OnShutdown` 收尾。直接启动会抛错，失败的架构不能重新初始化；工厂只在回滚成功时归还失败创建占用的 ID。
5. `Pause()` 和 `Resume()` 先广播 `ArchitectureBeforePauseEvent` / `ArchitectureBeforeResumeEvent`，再改状态并执行 `OnPause` / `OnResume`。它们不是 Unity 的暂停，也不会替调用方阻止 Core Command、Query 或默认 Carrier 写入；宿主用 `State` 控制输入、驱动及调用时机。
6. 正常关闭：`ArchitectureBeforeShutdownEvent` → `Shutting` → 扩展预清理 → `OnShutdown()` → 组件按登记顺序 `Deinit` → 解绑、清空事件总线及组件、撤销 ID 域写权限 → `Shutdown` → 向清理时仍有效的订阅派发 `ArchitectureAfterShutdownEvent`。**Before** 用于依赖组件的收尾，**After** 仅通知关闭成功；工厂在通知返回后移除实例并回收 ID。关闭失败会聚合错误并进入 `ShutdownFailed`，不发 After、不回收工厂 ID。关闭时清库不等同于逐个 `DestroyCarrier`，不要期待每个实例都发销毁事件。

**替换默认实现。** 不调用 `RegisterCoreDefaults()`，而是逐项显式登记你选择的实现及其依赖。默认组合为 `IIDService` → `IDService`（需 `IIDModel` → `IDModel`），`ICarrierService` → `BaseCarrierService`（需 `ICarrierModel` → `BaseCarrierModel`、`IIDService`、`ITagService` 和 `IMMCUtility`），`ITagService` → `BaseTagService`（需 `ITagModel` → `BaseTagModel`、`IIDService` 和 `ICarrierService`），`IMMCUtility` → `MMCUtility`。这些 Model 是配套内部数据所有者，不是业务层绕过服务修改存储的入口。

**在扩展回调里关闭。** 扩展用 `IArchitectureLifecycleCoordinator` 的 `ProtectExecution()` / `ProtectNotification()` 建立 `using` 作用域，或用 `SendProtectedEvent` 发送监听器快照；不要在受保护回调里直接 `Shutdown` / `Dispose`。手工架构调用 `RequestShutdown()`，工厂实例用 `ArchitectureFactory.RequestDestroyArchitecture(id)`，后者在成功关闭后才移出登记表和归还 ID。看 `ShutdownRequest.State` 判断是否被受理，看 `IsCompleted`、`Success`、`Error` 判断最终结果；排队请求的 `State` 保持 `Queued`，不是完成标志。自定义后端可在初始化阶段用 `RegisterShutdownPreparation(Action)` 安排正常关闭前清理，启动回滚不会执行它。

参考：[架构与工厂测试](../../Assets/Tests/Core/ArchitectureFactoryTests.cs)、[Demo 启停与帧驱动](../../Assets/Demo/Scripts/DemoSceneManager.cs)（Demo 派生 GAS 架构，因此另有帧驱动）。

## 通过命令修改，用查询读取，用事件通知

从输入侧发送 Command，让 Service/Model 完成修改；Query 返回 UI 需要的值或副本；写入成功后用事件通知 UI 重读。Command 与 Query 都由 `Send*` 同步设置 `Architecture` 并执行，别直接调用 `Execute()` 或 `Do()` 绕过入口，也不要跨会话复用同一个带可变输入的命令对象。Command 异常会记录日志并重抛，Query 异常直接外传；两者都不自动回滚已经发生的修改。`ICan…` 是扩展方法的能力提示，不是强制隔离：Query 仍可取得服务，所以项目应自行约束查询不写状态。

在上面的 `RegisterComponents()` 中加上 `RegisterModel(new ScoreModel());`（保留 `RegisterCoreDefaults()`）。业务脚本示例如下：

```csharp
using NexusFramework;

// 事件只携带写入后的值，不把可变的 Model 暴露给订阅者。
public struct ScoreChanged { public int Value; }

public sealed class ScoreModel : AbstractModel
{
    public int Score { get; private set; }

    // 每个会话有自己的 ScoreModel，初始化时从 0 开始。
    protected override void OnInit() => Score = 0;

    public int AddPoints(int points)
    {
        // 先更新状态再发送事件，订阅者可以在收到通知时读取新值。
        Score += points;
        this.SendEvent(new ScoreChanged { Value = Score });
        return Score;
    }
}

// 输入方发送命令表达写入意图；返回值是这次写入后的分数。
public sealed class AddScoreCommand : AbstractCommand<int>
{
    private readonly int points;
    public AddScoreCommand(int points) => this.points = points;
    protected override int OnExecute() => this.GetModel<ScoreModel>().AddPoints(points);
}

// 查询只返回当前分数，不改状态、不发送事件。
public sealed class ReadScoreQuery : AbstractQuery<int>
{
    protected override int OnDo() => this.GetModel<ScoreModel>().Score;
}
```

在已初始化的 `architecture` 上订阅再发送；完整的 UI 生命周期里将 `subscription` 保存在字段，在 `OnDisable` 或解绑时调用 `UnRegister()`，重新绑定时先清旧订阅。`UnregisterEvent<T>(handler)` 是持有原委托时的替代方法。无返回值命令继承 `AbstractCommand` 并重写 `void OnExecute()`，调用 `SendCommand(new YourCommand())`。

```csharp
// 先订阅再发送同步命令，以免错过本次写入；保存返回的注销句柄。
var subscription = architecture.RegisterEvent<ScoreChanged>(e => UnityEngine.Debug.Log(e.Value));
try
{
    // SendCommand 会为命令绑定当前架构并同步执行，返回后可立即查询新值。
    int afterWrite = architecture.SendCommand<int>(new AddScoreCommand(3));
    int displayed = architecture.SendQuery(new ReadScoreQuery());
    UnityEngine.Debug.Log($"After write: {afterWrite}; queried: {displayed}");
}
finally
{
    // 离开使用范围时注销；即使命令或查询抛错，也不留下旧监听。
    subscription.UnRegister();
}
```

新的会话预期事件值和查询值都为 `3`。架构事件必须是 `struct`，按类型和架构实例分发；单个监听器异常记录日志后继续处理，不会撤销写入。普通广播不是监听器快照，不要依赖监听器先后顺序或在回调内重排其他监听器。参考 [Demo 的架构事件订阅](../../Assets/Demo/Scripts/DemoSceneManager.cs)与 [载体销毁通知测试](../../Assets/Tests/Core/CarrierIndexTests.cs)。

### 把场景输入与 UI 绑定到会话

`IController` 是可选的能力接口，不注册到容器。让宿主在成功初始化后调用视图的 `Bind(owner, render)`，离场时先 `Unbind()` 再释放架构。下面的控制器沿用上文的 Score 示例；`render` 由视图传入，可更新 Unity UI 或输出日志。

```csharp
public sealed class ScoreController : IController
{
    // 实现 IController 不会自动注入架构；宿主通过 Bind 提供已启动的会话。
    public IArchitecture Architecture { get; set; }
    private IUnRegister subscription;

    public void Bind(IArchitecture owner, System.Action<int> render)
    {
        // 切换或重复绑定前先解绑旧会话，避免一个事件触发多次渲染。
        Unbind();
        Architecture = owner;
        subscription = this.RegisterEvent<ScoreChanged>(change => render(change.Value));
        // 事件只报告后续变更，立即查询一次以绘制初始分数。
        render(this.SendQuery(new ReadScoreQuery()));
    }

    public void AddPoints(int amount)
    {
        // 控制器只把输入转为命令；未绑定或已解绑时忽略交互。
        if (Architecture != null) this.SendCommand<int>(new AddScoreCommand(amount));
    }

    public void Unbind()
    {
        // 只解除本控制器的订阅；架构由宿主管理，控制器不负责 Dispose。
        subscription?.UnRegister();
        subscription = null;
        Architecture = null;
    }
}
```

在新的会话中 `Bind` 应先渲染 `0`；调用 `AddPoints(3)` 后渲染 `3`，解绑后继续向原架构发送命令也不会再刷新这个控制器。数据来自同一个会话，不依赖 `FindObjectOfType`、全局静态架构或自行调用命令的 `Execute()`。切换会话时把视图重新绑定到**新**架构，不复用旧订阅和 Carrier 句柄。

### 只刷新一个控件或局部对象

- 单值绑定用 `BindableProperty<T>`；对 UI 暴露 `IReadonlyBindableProperty<T>`。用 `RegisterWithInitValue` 先渲染当前值，再监听后续变更；`SetValueWithoutEvent` 只写不通知，适合显式批量刷新前的初始化。变更比较器为**每个闭合泛型的静态属性**，`WithComparer` 会影响同类型的其他实例，不是单控件设置。
- 局部信号用 `EasyEvent` 或 `EasyEvent<T>` / `EasyEvent<T,K>` / `EasyEvent<T,K,S>` 的 `Register` 与 `Trigger`；无参 `EasyEvent.RegisterWithACall()` 先执行一次回调再登记。`new EasyEvents()` 可按具体 `IEasyEvent` 类型建局部表，用 `GetOrAddEvent<T>()` 取用；静态 `EasyEvents.Register<T>()` / `Get<T>()` 是全局表，不随架构关闭清空，重复登记同类型会抛错。局部事件与绑定回调的异常不会像架构事件一样被隔离，调用方负责处理。

```csharp
var score = new BindableProperty<int>(0);
// 业务持有可写属性，视图只拿只读接口，不能反向改分数。
IReadonlyBindableProperty<int> readOnlyScore = score;
// 先回调初始值 0，再监听改为 3 的通知；解绑后不再接收变化。
var binding = readOnlyScore.RegisterWithInitValue(value => UnityEngine.Debug.Log(value));
try { score.Value = 3; }
finally { binding.UnRegister(); }
```

### 历史、撤销与业务协议

当前 Core 没有 Command 历史、撤销/重做栈、自动重放或名为 `Protocol` 的独立子系统。若项目需要撤销，由会话级 Model 保存**已成功操作**的补偿记录，Service 校验目标仍然有效后执行补偿，再按结果移动撤销/重做指针并通知 UI；失败不要假装恢复成功。涉及数值覆盖、删除或多个效果时记录足以补偿的旧状态，不能简单假设每条命令可逆。跨会话历史用业务稳定键和有版本的业务 DTO，不能保存 Command 对象、事件监听器或 Carrier 数字句柄。模块之间可用自定义 Service 接口、命令、查询和 `struct` 事件约定业务协议；公开 Carrier 批次契约是写入请求接口，不是事务或历史机制。

## 用 Carrier 和 Trait 管理多实例状态

1. 从已启动架构取 `ICarrierService`。`CreateCarrier("example:player")` 在默认后端按需注册类型并创建；也可先 `RegisterType(typeKey)`、再 `CreateCarrier(typeId)`。`GetTypeId` / `GetTypeName` 返回类型映射，`GetCarrierTypeId(carrierId)` 查实例所属类型。类型键、类型编号和实例句柄不可混用；数字 `0` 表示失败/无效。
2. 以具体 C# 类型挂载 Trait，每个载体同一类型只允许一份。继承 `DataTrait`（或实现 `IDataTrait`），用 Unity 可序列化字段保存默认 `ToJson()` / `FromJson()` 所需的数据；推荐公开无参构造并保留通过反射创建的类型（特别是 IL2CPP/代码裁剪）。`AddTrait<T>(id)` 使用默认值，`AddTrait(id, typeof(T), json)` 用描述初始化；失败返回 `false`，重复添加**不会覆盖**。`BasicInfoTrait` 可直接用作名称、描述、图标路径与活跃状态的数据。
3. 用 `HasTrait<T>`、`GetTraitTypes` 做存在检查；实时后端的 `GetTrait<T>` 和 `GetAllTraits` 通过 JSON 返回**脱离存储的副本**，改副本不会回写，也不要假设副本保留非序列化状态。`ScriptableObjectDataTrait` 读取会生成 Unity 对象副本，宿主用完需 `Destroy`（非 Play Mode 按 Unity 规则处理），不要销毁服务内部对象。`FindCarriersWithTrait<T>()`、`FindCarriersWithTraits(typeof(A), typeof(B))` 按具体类型反查（交集）；按业务分组或类型反查优先于扫描全部载体。
4. `RemoveTrait<T>` 清理该 Trait；`DestroyCarrier` 清理全部 Trait、索引和 Tag，再广播 `CarrierDestroyedEvent`。销毁无逐条 Tag 移除事件；外部保存的映射、UI、Unity 对象及业务引用需由其所有者自行解绑。不要在事件后继续使用旧句柄：之后同类型的新实例可能复用它。自定义索引清理若抛异常，默认服务记录日志且不归还该句柄，不能把 `DestroyCarrier` 返回 `true` 当成所有外部清理都成功。

### 修改数值，而不是改读出的 Trait

数值字段通过 `ICarrierNumericTrait` 暴露键和读写方法；写入方调用 `ModifyValue`，由存储服务读取旧值、用 `IMMCUtility` 求值，再让 Trait 接受结果。业务约束写在 `TrySetValue`；返回 `false` 时不要留下副作用。默认实时后端没有通用的「改任意 Trait 字段」API；需要变化的非数值状态要设计自己的写入路径或明确使用移除后重新挂载（后者不是事务）。

```csharp
using System;
using NexusFramework.DataCarrier;

// Trait 的序列化数据随载体保存；这里用可序列化字段存储血量。
[Serializable]
public sealed class HealthTrait : DataTrait, ICarrierNumericTrait
{
    public double Health = 100;

    // 数值契约按字段键选择槽位。未知键返回 false；out 为 0 本身不表示读取成功。
    public bool TryGetValue(string key, out double value)
    {
        value = key == nameof(Health) ? Health : 0;
        return key == nameof(Health);
    }

    public bool TrySetValue(string key, double value)
    {
        // 先校验字段和业务下限，拒绝时不要改动已存的血量。
        if (key != nameof(Health) || value < 0) return false;
        Health = value;
        return true;
    }
}
```

以下片段使用已启动架构的实时 `carriers` 和已创建的 `player`；应读到 `220`：

```csharp
// 此片段要求目标是实时载体且尚未挂载 HealthTrait；前一步失败时不冒进执行后面的写入或读取。
if (carriers.AddTrait<HealthTrait>(player) &&
    carriers.ModifyValue(player, typeof(HealthTrait), nameof(HealthTrait.Health), new[]
    {
        // 虽然 Multiply 写在前面，但 MMC 先执行 BaseAdd，再执行 Multiply；结果为 (100 + 10) × 2 = 220。
        new CarrierModifier(CarrierModifierOperation.Multiply, 2),
        new CarrierModifier(CarrierModifierOperation.BaseAdd, 10)
    }) &&
    carriers.TryGetValue(player, typeof(HealthTrait), nameof(HealthTrait.Health), out var health))
{
    // 日志输出通过服务读回的已存值，不是修改过的 Trait 副本。
    UnityEngine.Debug.Log(health);
}
```

Core MMC 顺序为「基础覆盖 → 基础加减 → 乘除 → 终值加减 → 终值覆盖」，同阶段按列表顺序，覆盖取最后一条。下一次从上次的**当前值**开始，不另存基础值。`GetUtility<IMMCUtility>().TryEvaluate(...)` 也可只求值不写入；默认工具拒绝未知操作、除零、非有限输入/中间结果，失败时输出原值。默认实时 `ModifyValue` 不会自动为业务广播数值变更事件。参考 [MMC 运算回归](../../Assets/Tests/Core/CarrierMmcTests.cs)、[Trait 副本与往返测试](../../Assets/Tests/Core/CarrierTraitSerializationTests.cs)。

### 按标签和业务关系查找

**Tag 表达可组合的分类或状态，不是实体身份。** 用 `ITagService.AddTag` / `RemoveTag`，或者 `AddTags` / `RemoveTags`（返回实际改动条数）；成功变更后发布 `CarrierTagAddedEvent` / `CarrierTagRemovedEvent`。无效载体、无效键或重复挂载不会产生成功变更；托管恢复入口 `RestoreTags` 不发添加事件。键大小写敏感，`TagKey.TryNormalize` 会裁掉每段首尾空白、拒绝空段。`InternTag` 会登记键，`TryGetTagId` 不会；`GetTagKey` 可反查当前后端的槽位，槽位不能跨后端、跨架构或写入存档。

```csharp
// 只显式挂载子标签。层级查询可以命中父标签，精确查询不会把父标签当成已挂载。
tags.AddTag(player, "state.combat.ready");
bool matchesParent = tags.HasTag(player, "state.combat");       // true
bool storesParent = tags.HasExactTag(player, "state.combat");   // false，除非另外显式挂载父标签
// 从有 entity.player 标签的候选中排除 state.disabled 及其子标签。
var available = tags.FindCarriersWithTags(new TagQuery(
    all: new[] { "entity.player" }, none: new[] { "state.disabled" }));
```

父查询命中子 Tag，反向不成立；`GetTags` / `GetTagCount` 只看显式挂载。`HasAllTags`、`HasAnyTag`、`HasNoneTags` 检查单个实例；若需要存在保证先检查 `IsCarrierKnown`（无匹配不等于载体存在）。组合反查对 `all` 取交集、`any` 取并集并与 `all` 合并筛选，再排除 `none`；空条件返回空集。默认实时后端仅 `none` 时以**曾成功挂载 Tag 且仍存活**的载体为候选，不含从未挂载的载体。详细边界见 [Core Tag 测试](../../Assets/Tests/Core/CoreTagTests.cs)。

**业务索引表达可反查的关系。** 载体创建后在初始化好的服务上登记唯一表名，再写映射：

```csharp
// 账号与载体是一对一关系：同一账号被重新绑定时，新载体替换原映射。
var byAccount = new CarrierIndex<string>("example.player.by-account");
// 把索引注册到当前载体服务，载体移除时服务才能通知索引一起清理。
carriers.RegisterIndex(byAccount);
byAccount.Bind(player, "example:account.alex");
int found = byAccount.TryGetCarrier("example:account.alex");

// 区域是分组关系：多个载体可加入同一区域，一个载体也能加入多个分组。
var byRegion = new CarrierGroupIndex<string>("example.players.by-region");
carriers.RegisterIndex(byRegion);
byRegion.Add("example:region.north", player);
var members = byRegion.Get("example:region.north");
```

- `CarrierIndex<TValue>` 双向一对一，同值后绑定者驱逐前者；`TryGet`、`TryGetCarrier`、`Unbind` 用来查阅或解除。`OnBindingRemoved` 可用于跟进显式解绑、冲突驱逐和销毁；当前实现同一载体换值时只移除旧反向项，不为该旧值另发回调，需要时业务自行通知。
- `CarrierGroupIndex<TKey>` 多对象共享一个分组，对象也可属于多个组；用 `Get`、`KeysOf`、`Remove`、`RemoveAll`、`RemoveCarrierFromAll` 管理成员。重复加入同一条关系返回 `false`。这两个索引用 `int` 作为值/组键时会把它当作被引用的载体句柄参与清理，业务整数键请用专用键类型或字符串，避免碰号误清。
- 用 `GetIndex` / `TryGetIndex<T>` 查登记结果；重名不同对象保留第一张表。自定义 `ICarrierIndex` 要实现 `OnCarrierRemoved` 清理载体的全部角色，回调不要抛错。`UnregisterIndex(name)` 只移出登记，不清空你手上的表；注销后自行释放或清空派生关系。不要把同一张表沿用到另一架构。索引不写入托管存档，读档后业务自行重建。参考 [索引测试](../../Assets/Tests/Core/CarrierIndexTests.cs)。

## 区分稳定键和运行时 ID

键用于配置、扩展内容和长久引用；运行时 ID 用于已加载的数据查询，离开所属架构或域就没有意义。新内容用 `example:item.potion` 这种 `<namespace>:<path>` 格式；`IdKey.TryParse(key, requireNamespace: true, out ...)` 可在入口拒绝无命名空间的旧键，比较采用规范化后的大小写敏感字符串。`entity.player` 是 Tag，不是 Identity 键或 Carrier 类型 ID。

```csharp
// 使用 NexusFramework.Identity；architecture 已启动。
var ids = architecture.GetService<IIDService>();
// 域划分独立的标识空间；稳定键用于配置和存档，definitionId 仅供当前运行时查找。
const string domain = "example.item.definition";
const string key = "example:item.potion";
// 登记新键或复用域中已有的编号；TryGetKey 只反查，不会自动创建键。
int definitionId = ids.Intern(domain, key);
if (definitionId > 0 && ids.TryGetKey(domain, definitionId, out var stableKey))
{
    UnityEngine.Debug.Log(stableKey);
}
```

- `Intern` 同键取回同 ID；`TryGetId`、`TryGetKey`、`IsAlive` 只查询。无键的临时编号用 `Allocate(domain, typeId: ...)`（类型标记可省略；有标记时用 `TryGetTypeId` 读取）；无键条目不能反查字符串。`TryBind` 适配已有正整数映射，同键同号幂等、冲突不覆盖，不用于定义持久身份或替代来源判重。`Release` 按键或号解除映射；释放前先解除业务引用，默认应用域会复用数字。ID 服务并非线程安全，通常从 Unity 主线程调用。
- 扩展如果独占域：组件实现 `IIdDomainConsumer`，用 `IdDomains` 声明精确域或以 `/` 结尾的前缀，选定是否复用及 `IdKey` / `PlainText` 键规范；架构通过 `BindIdDomain` 交付 `IdDomainAccess`，将凭证存于所有者私有字段，**待绑定阶段结束后**再写入。可用授权调用 `TryOpenDomain`；共享新号前缀只支持无键发号，回收仍各子域独立。重叠声明会阻止启动；普通调用方可读保留域，不能写入或抢占子域；凭证在架构终止后撤销。不要通过旧的 `carrier.instance` 域查活或查类型，改走 `IsCarrierValid` / `GetCarrierTypeId`；默认托管实例按类型分域并在架构内保证存活句柄不重号。
- 只需要不依附架构的容器时，可自行拥有 `IdRegistry`：`GetOrCreateIndex` 管理键与编号，`GetOrCreateAllocator` 管理可回收的纯编号，`GetOrCreateTypedAllocator` 附带类型检查。`KeyIndex` 可通过 `KeyIndexOptions` 和 `IIdNamespaceAuthority` 配置命名空间校验、最大值和诊断。用 `TryIntern` / `TryRegister` 检查冲突及原因，`Remove` / `Free` 处理回收，宿主用 `Clear` 或丢弃实例清空独立状态。这些对象**不共享** `IIDService` 的占用和授权，不能拿发出的编号代替 Carrier、Tag 槽位或已登记的域 ID。

参考：[ID 服务测试](../../Assets/Tests/Core/IDServiceTests.cs)、[类型域与复用测试](../../Assets/Tests/Core/CarrierTypeDomainTests.cs)、[KeyIndex 测试](../../Assets/Tests/Core/KeyIndexTests.cs)、[独立注册表测试](../../Assets/Tests/Core/IdRegistryTests.cs)。

## 保存与恢复托管载体

Core 提供的是**默认托管 Carrier** 的序列化，不是整个游戏的存档系统。`SerializeCarrier` / `DeserializeCarrier`、`SaveToFile` / `LoadFromFile` 属于具体的 `BaseCarrierService`，不是 `ICarrierService` 契约；快照后端或自定义后端不能假定有这些入口。

在上面的实时示例中，可以在同一架构内复制已持有的玩家数据。新建实例后检查所需 Trait、Tag；`Restored player` 后面的数字只是新运行时句柄：

```csharp
// 托管序列化是 BaseCarrierService 的能力，不对所有 ICarrierService 后端开放。
if (architecture.GetService<ICarrierService>() is BaseCarrierService storage)
{
    // 把该载体的托管数据写成 JSON；失败时不传给恢复接口。
    var json = storage.SerializeCarrier(player);
    if (json != null)
    {
        // 恢复会新建载体而非覆盖原实例；请使用返回的新句柄读取和重建索引。
        var restored = storage.DeserializeCarrier(json);
        if (restored > 0)
        {
            UnityEngine.Debug.Log($"Restored player: {restored}");
            // 此示例不留副本；实际应用保存新句柄并重建索引。
            storage.DestroyCarrier(restored);
        }
    }
}
```

1. **写之前**停掉对该批状态的并发修改。业务另存存档版本、Model 状态和业务对象键；托管 JSON 记录 `typeKey`、Trait 类型信息和数据、排序后的 Tag 键，不保存运行时 Carrier/类型 ID、绑定表、工厂 ID 或 Unity 场景状态。
2. **Trait 若含运行时域 ID**，实现 `IIdRefTrait`。`CaptureIdRefs(List<IdRef>)` 按固定顺序记录 `Domain` 和 `Id`，并把副本上对应字段置 `0`；库在副本上捕获再序列化。`ApplyIdRefs(IReadOnlyList<IdRef>)` 按同一顺序写回解析的 `Id`。先在目标架构登记依赖的稳定键，再恢复载体；找不到键或无键句柄会恢复为 `0`，不要用此机制持久化裸 Carrier 实例句柄。跨载体业务引用要由项目用稳定实例键做二次连接。
3. **恢复时**优先解析程序集限定 Trait 类型名，失败再走 `TraitTypeRegistry` 的类型名查找；需要时提前显式 `Register<T>()`。类型重名、重命名、跨程序集移动或裁剪都可能影响旧档；宿主应版本化 DTO 并处理迁移。缺 `typeKey` 的旧载体记录会失败，未知/失败的 Trait 可能被跳过；仅返回正句柄并不证明所有字段齐全，恢复 Tag 不广播 `CarrierTagAddedEvent`。
4. **恢复后**保存拿到的新句柄，重建业务索引、对象绑定与 UI，再开放输入。`SaveToFile(path)` 和 `LoadFromFile(path)` 是同步便利方法（路径可位于 `Application.persistentDataPath`），无逐条失败结果，也不是原子保存。`LoadFromFile` 会追加创建而不清空，单项可能失败、已加载数据不会回滚。需要全有或全无时，在独立的暂存会话里逐条恢复、校验后再替换，并由业务负责临时文件和提交策略；失败时丢弃暂存会话。

参考：[Trait 兼容与稳定引用往返测试](../../Assets/Tests/Core/CarrierTraitSerializationTests.cs)、[托管 Tag 恢复测试](../../Assets/Tests/Core/CoreTagTests.cs)。

## 选择实时或快照读写

| 场景 | 模式和接入方式 |
|---|---|
| 普通 Unity 对象逻辑或 UI 希望写入后立即查询 | 默认 `BaseCarrierService`；`ReadMode == CarrierReadMode.Realtime`。写入成功即生效，不需帧驱动。 |
| 大量对象在统一帧边界读取已发布状态，写入延后生效 | 使用同一工作区的 ECS 扩展，`ReadMode == CarrierReadMode.Snapshot`。生产于本地预览包，不是 Core 的开关，详见 [G005 ECS 快照接入](G005-ecs-snapshot.md)。 |

用 `ICarrierBatch.Submit` 一次提交创建、挂载和写入等请求。`CarrierPendingReference` 仅让本次执行（实时提交或快照同一执行帧）中的写入指向本次创建的 Carrier，不是可查询的 ID，不能跨执行保存；等创建结果成功再取 `CarrierId`。先查实现的 `ICarrierBatchCapabilities.Supports(kind)`；默认 Core 批次只支持 `CreateCarrier`、`AddTrait`、`ModifyValue`、`AddTag`、`DestroyCarrier`，不支持的操作会使整批 `Rejected`。实时单独调用仍可移除 Trait / Tag；按来源的 Tag、规则求值与原子多字段操作是扩展能力，不是默认后端的批次功能。

```csharp
// 创建前还没有实例句柄，用同一个临时引用把本批的创建、Trait 和 Tag 操作串起来。
var pending = new CarrierPendingReference();
var result = carriers.Submit(new[]
{
    CarrierOperation.CreateCarrier("example:player", pending),
    CarrierOperation.AddTrait(pending, typeof(HealthTrait)),
    CarrierOperation.AddTag(pending, "entity.player")
});
// Executed 只表示实时批次执行过，先确认创建项成功，再取真正的 CarrierId。
if (result.State == CarrierBatchState.Executed && result.Results[0].Success)
{
    int created = result.Results[0].CarrierId;
    bool setupSucceeded = result.Results[1].Success && result.Results[2].Success;
    // 批次不是事务，不会自动撤销部分成功；演示中由调用方销毁未完整初始化的对象。
    if (!setupSucceeded) carriers.DestroyCarrier(created);
    // 成功时由业务所有者保存 created，并在生命周期结束时销毁。
}
```

实时默认后端按「创建 → 挂 Trait → 改值 → 加 Tag → 销毁」执行，结果仍按提交顺序返回。`Executed` 只说明执行过，必须逐项看 `Success` / `Status`；批次不是事务，失败不会撤销此前成功项。快照模式下 `Queued` 或 `ModifyValue(...) == true` 只说明受理，当前查询仍读取旧快照；要在发布后查 `Receipt.IsCompleted`、逐项结果和 `Error`。`TryRegisterCompletion` 不会补发已完成的回执，也没有注销句柄；回调中避免持有已销毁的宿主，可改用所有者轮询。不要把测试替身的帧推进方法复制到应用，按 [G005](G005-ecs-snapshot.md) 接入实际后端。参考 [实时批次与保留域测试](../../Assets/Tests/Core/CarrierTypeDomainTests.cs)、[Core 快照契约测试](../../Assets/Tests/Core/CarrierSnapshotTests.cs)（可控帧替身）。

## 诊断与下一步

| 遇到的现象 | 首先检查 |
|---|---|
| 工厂返回 `null` 或组件找不到 | 看 Console 首个启动错误、类型登记、公开构造器、契约键、组件依赖及 `State`；使用 `GetRegisteredFrameTypes()` / `IsFrameTypeRegistered()` 核对工厂类型。 |
| 载体存在，但读不到字段 | 检查持有的是同一个架构的有效实例句柄、Trait 精确类型、字段键和后端 `ReadMode`；分别打印 `GetTraitTypes`、`GetCarriersByType` 或 `TryGetValue` 的结果。 |
| 数量或派生关系不对 | 用 `TotalCarrierCount`、`TotalTraitCount`、`GetCarrierCount(typeId)`、`GetAllIndexes()` 与各表 `EntryCount` 检查；载体销毁前后核对订阅、索引、Tag 和手工映射。诊断统计和遍历可能分配，不要在帧热路径每次全扫。 |
| UI 没刷新，或刷新了两次 | 确认在同一架构订阅、没有重复绑定、没有在 `Disable` 后遗留订阅；确认 Tag 确实改变、恢复不是静默路径，快照已经发布，或业务确实发送了数值变化事件。 |
| 旧档部分恢复或引用成了 `0` | 优先查加载日志、程序集限定名与目标架构的域/键登记；逐条校验恢复数据，不能只看 `LoadFromFile` 输出的条数。 |

Core 没有自带的运行时调试面板、命令历史查看器或独立存档调试器。排查使用 Console、上述公共查询以及 Unity Test Runner 中的仓库用例。`TransitionalApiAttribute` 是包维护用的 Editor 元数据，与 `Obsolete` 一起声明替代 API，不是运行时诊断功能。`IOCContainer`、`TypeEventService`、`CarrierBatchExecutor` 等可供基础设施复用，普通业务优先从架构和服务契约接入，不直接管理架构内部容器或绕过后端提交。

## 下一步

- 做一个新功能时，先确定 Model 或 Carrier 的状态所有者，再决定 Command、Query 和通知边界；最后验收对象销毁和架构关闭。
- 需要快照、帧回执或扩展操作，前往 [ECS 指南](G005-ecs-snapshot.md)；技能与战斗流程见 [GAS 指南](G003-gas-quickstart.md)。
- 查看 [Core 已知问题](../issues/IS001-core.md)及[示例验证](../tests/T008-developer-guides.md)。Unity Editor 已执行启动、数值、消息/UI 委托及单载体 JSON 往返；未覆盖实际 UI 场景的挂载、所有 Identity/索引用法或 Player 构建。
