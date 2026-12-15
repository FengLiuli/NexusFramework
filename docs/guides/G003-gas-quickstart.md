# G003 GAS：制作角色、技能与战斗效果

本指南说明 **GAS `2.2.1` 补丁候选**。严格引用校验、配置副本和宿主类型目录需要配套候选源码；已发布的 `gas-v2.2.0` 不包含这些后续修改。

## 内容清单

最后编辑版本：2.2.1（候选）

本文面向用 NexusFramework 制作 Unity 玩法的开发者，适用于 **Core `2.2.0`、ECS `0.2.0-pre.2` 与 GAS `2.2.1` 的配套候选组合**。当前 `GASArchitecture` 在同一个 Carrier 根实体上启用战斗能力；写入通过请求提交，读取来自已发布快照。若你安装的是 Core/GAS `2.1.0` 的 Git 包，请改用 [G006 发布版 GAS](G006-released-packages.md#released-gas)。

新宿主先从[接入自己的工程](#接入自己的工程)跑通 HP 示例；遇到扣费、冷却、效果堆叠或 UI 刷新时，转到 [G007 战斗配方](G007-gas-recipes.md)。

| 内容 | 状态 | 依据 |
|---|---|---|
| [宿主装配、帧循环和最小闭环](#接入自己的工程) | 已完成 | 未发布工作区：[T008](../tests/T008-developer-guides.md)编译了整段示例，在 Unity Editor 以手工逻辑步验证发布后 HP `100 → 75`；未操作场景按键。 |
| [角色、数值与标签](#角色与-asc) | 正在进行 | 按 `BattleRuntime`、ECS Carrier/Tag 实现和用例核对。 |
| [技能、效果、表现与扩展](#ability制作和触发技能) | 正在进行 | 按生产管线核对；局部未接通的入口在相应章节标明。 |
| [存档和工具交接](#存档与读档) | 正在进行 | 说明公开能力边界；未执行装包或表生成。 |
| [仓库 Demo](#在仓库打开-demo) | 正在进行 | 源码走查；未重新运行当前工作树的场景。 |

## 在仓库打开 Demo

使用 [ProjectVersion.txt](../../ProjectSettings/ProjectVersion.txt) 声明的编辑器打开仓库，待包解析完成后，打开 [EmberheartDemo](../../Assets/Demo/Scenes/EmberheartDemo.unity)。这个场景不随 GAS UPM 包分发，也不需要先导表。[场景驱动](../../Assets/Demo/Scripts/DemoSceneManager.cs)分两轮等回执：先创建玩家和敌人，再添加属性集并授予技能；看到 `Demo ready!` 后再用 `Q`、`W`、`E`、`R` 提交火球、治疗、中毒、强化请求，用 `F1` 读 HP/MP/ATK。

[Demo 技能配置](../../Assets/Demo/Architecture/DemoAbilities.cs) 与 [Demo 架构](../../Assets/Demo/Architecture/DemoGameArchitecture.cs) 使用运行时类型全名。`Q` 触发的是施法者自身的火球：先扣 30 MP，再对自己施加 50 HP 伤害，触发 30 个逻辑步的冷却并结束。它不是选中敌人的示例。以实际发布的数值、激活事件与冷却标签判断结果，不把技能授予回执当作出招成功。

## 接入自己的工程

1. 按[安装指南](G001-install-and-release.md)接入同一份源码中的 Core、ECS、GAS；不要在已包含三套源码的工程里重复安装。自有 asmdef 使用本文 API 时引用 `NexusFramework`、`NexusFramework.ECS`、`NexusFramework.GAS`；声明自定义逻辑的 `Entity` 构造参数还需引用 `Unity.Entities`。事先解析 Unity 包依赖。
2. 继承 [`GASArchitecture`](../../Assets/NexusFramework.GAS/GASArchitecture.cs)。它已注册 `ECSRuntimeService`、`ICarrierService`、`ITagService`、`BattleRuntime`、`IAbilityWorldService`、`ConfigModel`、`CueService` 和配置加载器。要追加自己的组件，在 `RegisterComponents()` 调用 `base.RegisterComponents()` 后注册，别重复注册默认契约。编程式配置写在 `OnInit()`；`base.OnInitialized()` 按当时的 Tag 配置安装 BattleRuntime。手动 `new` 要调用 `Initialize()`；走 Core 架构工厂时为子类提供 `public (byte instanceId)` 构造函数，参见 [Core 指南](G002-core-quickstart.md)。
3. 在 Unity 主线程由**一个宿主**驱动每个架构实例：`TryBeginFrame()` → 游戏读取与提交请求 → 在 `finally` 中 `EndFrame(Time.deltaTime)`。别同时从 `Update` 和 `FixedUpdate` 结算。每份架构有独立 World，不要用 `World.DefaultGameObjectInjectionWorld` 操作这些实体。
4. 结束时先停止输入与帧驱动，再注销跨对象订阅并 `Dispose()`。不要靠等待 `WaitForFixedUpdate` 推进 GAS；如果没有宿主调用 `EndFrame`，时间轴和效果就不会推进。

### 哪一步才算成功

| 观察点 | 含义 |
|---|---|
| `Request*` 返回 `CarrierBatchState.Rejected` | 没有入队，例如非法配置、缺少 Ability/Effect 配置或在未开启首帧时提交。 |
| 返回 `Queued`、拿到 `Receipt` | 已收集；与角色创建、激活、造成伤害等玩法结果不是一回事。 |
| `EndFrame(elapsedSeconds)` | 执行队列，按累计秒数跑零到多个 `BattleFixedStep`；生成候选快照。`EndFrame(0f)` 能处理结构请求，但不推进战斗时钟。 |
| 下一次 `TryBeginFrame()` | 先发布快照，再完成回执，然后分发事件。回执回调和事件订阅都能读到这次发布的数据；回调新提交的操作走下一个执行批次。 |
| `receipt.Results` 每项 `Success` | 该操作成功执行，例如找到已授予技能并提交激活标记。不代表冷却/消耗检查通过，也不代表效果通过免疫检查。 |

使用 `receipt.TryRegisterCompletion(callback)`，注册失败且回执已完成时直接读 `receipt.Results`。创建 ASC 有两项结果，要都检查，不能只取第一项 ID；同一帧安排销毁与修改时，操作仍可能因目标代次或销毁冲突而失败。回执是结构操作结果，不是异常回滚事务。

### 最小闭环：按 Space 扣 25 HP

把以下代码保存为 `GasQuickStart.cs`，将 `GasQuickStart` 挂到场景物体。有旧版 Input Manager 或 Both 的工程可直接按 `Space`；只用新输入系统时替换 `Input.GetKeyDown`。初次发布时应读到 `100`，再等属性变更发布，才应看到 `75`。按键时打印的是**激活请求**的失败，不把请求成功当作伤害成功。

```csharp
using NexusFramework;
using NexusFramework.DataCarrier;
using NexusFramework.GAS;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Events;
using NexusFramework.GAS.Models;
using UnityEngine;

// 用 GASArchitecture 获得已装配的一套 ECS 与战斗运行时，脚本不再单独初始化第二个 World。
public sealed class ExampleGasArchitecture : GASArchitecture
{
    public const string ActorType = "example:hero";
    // 预设、属性集、属性、技能、效果属于不同的配置表；这些编号都不是运行时 Carrier 句柄。
    public const int Preset = 1, Stats = 1, Health = 1, Hit = 11, Damage = 21;

    public ExampleGasArchitecture() { }
    public ExampleGasArchitecture(byte instanceId) : base(instanceId) { }

    protected override void OnInit()
    {
        base.OnInit();
        // 在架构启动时准备完整的代码配置；不依赖 JSON 加载器补全定义。
        var config = GetModel<ConfigModel>();
        // 为预设提供血量属性；读写时用属性集和属性 Code 共同定位。
        config.RegisterAttrSetDef(Stats, new AttrSetDef
        {
            AttrSetCode = Stats,
            Attributes = new[] { new AttrInitDef { Code = Health, InitValue = 100f,
                UseMinValue = true, MinValue = 0f, UseMaxValue = true, MaxValue = 100f } }
        });
        // 这里没有持续时间组件，因此是瞬时效果：扣基础血量，不会随倒计时撤回。
        config.RegisterEffect(Damage, new GameplayEffectComponentConfig[]
        {
            new MCConfModifiers
            {
                modifierSettings = new[] { new ModifierSetting { AttrSetCode = Stats,
                    AttrCode = Health, Operation = GEOperation.Minus, Magnitude = 25f,
                    MMC = new NexusFramework.GAS.ECS.MMCConfig() } }
            }
        });
        // 显式注册内置逻辑，技能配置里的键必须和注册键完全一致。
        var logic = typeof(ALApplyEffect);
        BattleTypes.Abilities.Register(logic.FullName, logic, typeof(XParamEffectIDs));
        config.RegisterAbility(Hit, new AbilityComponentConfig[]
        {
            new ConfAbilityBaseInfo { Code = Hit, Level = 1 },
            // 激活逻辑接收效果编号数组，本例在技能拥有者身上执行 Damage。
            new MCConfAbilityLogic { AbilityLogicType = logic.FullName,
                Param = new XParamEffectIDs(new[] { Damage }) }
        });
        // 预设引用已登记的属性集和技能；创建角色时按这个预设初始化 ASC。
        config.RegisterAscConfig(Preset, new AscConfigData
        {
            Level = 1, AttrSetIds = new[] { Stats }, AbilityIds = new[] { Hit }
        });
    }
}

public sealed class GasQuickStart : MonoBehaviour
{
    private ExampleGasArchitecture _gas;
    private IUnRegister _healthListener;
    // 只有创建和启用都成功且已发布后才保存角色句柄；初始 0 表示尚不可用。
    private int _actor;
    private bool _requested;

    private void Start()
    {
        _gas = new ExampleGasArchitecture();
        _gas.Initialize();
        // 载体类型在提交之前登记。ECS 不会因收到创建请求自动登记类型。
        if (_gas.GetService<ICarrierService>().RegisterType(ExampleGasArchitecture.ActorType) <= 0)
            throw new System.InvalidOperationException("Could not register actor type.");
        // 监听已发布的变化，只显示本角色的血量；首次显示仍需要发布后主动查询。
        _healthListener = _gas.RegisterEvent<GASAttributeChangedEvent>(change =>
        {
            if (change.CarrierId == _actor && change.AttrSetCode == ExampleGasArchitecture.Stats &&
                change.AttrCode == ExampleGasArchitecture.Health)
                Debug.Log($"HP: {change.NewValue}");
        });
    }

    private void Update()
    {
        // 先发布前一执行帧，并派发回执和事件；未成功开帧就不要执行本轮输入或封口。
        if (_gas == null || !_gas.TryBeginFrame()) return;
        try
        {
            if (!_requested)
            {
                _requested = true;
                // 将创建与启用排入当前帧，传入 GameObject 建立表现绑定；这一步还拿不到角色 ID。
                var create = _gas.RequestCreateGASCarrier(ExampleGasArchitecture.ActorType,
                    ExampleGasArchitecture.Preset, gameObject);
                Observe(create, receipt =>
                {
                    // 两项分别是创建载体、启用 ASC；都成功才能从首项取 ID 并读取已发布属性。
                    if (receipt.Results.Count != 2 || !receipt.Results[0].Success || !receipt.Results[1].Success)
                    {
                        Debug.LogError("Could not create and enable the actor.");
                        return;
                    }
                    _actor = receipt.Results[0].CarrierId;
                    if (_gas.TryGetAttribute(_actor, ExampleGasArchitecture.Stats,
                        ExampleGasArchitecture.Health, out var hp)) Debug.Log($"Initial HP: {hp}");
                });
            }
            else if (_actor > 0 && Input.GetKeyDown(KeyCode.Space))
            {
                // 只对已发布角色提交技能。回执成功不表示伤害已经生效，以属性变化为准。
                Observe(_gas.RequestActivateAbility(_actor, ExampleGasArchitecture.Hit), receipt =>
                {
                    if (receipt.Results.Count != 1 || !receipt.Results[0].Success)
                        Debug.LogError("Activation request failed.");
                });
            }
            // ALApplyEffect 不会自动结束。此示例只验证首次激活；重放前先结束。
        }
        // 每次成功开帧都封口一次；传入经过的秒数推进逻辑步，结果等下一次开帧发布。
        finally { _gas.EndFrame(Time.deltaTime); }
    }

    private static void Observe(CarrierBatchResult request, System.Action<CarrierBatchReceipt> onCompleted)
    {
        // 未入队时没有可以等待的回执，立即记录失败而不是继续执行回调。
        if (request.State != CarrierBatchState.Queued || request.Receipt is not { } receipt)
        {
            Debug.LogError("Battle request was not queued.");
            return;
        }
        // 已完成的回执不会补发回调；此时显式读结果，避免漏掉完成通知。
        if (!receipt.TryRegisterCompletion(onCompleted) && receipt.IsCompleted) onCompleted(receipt);
    }

    private void OnDestroy()
    {
        // 先断开场景监听，再释放战斗架构和它拥有的 World。
        _healthListener?.UnRegister();
        _gas?.Dispose();
        _gas = null;
    }
}
```

如果只想验证效果，不必先授予技能：在角色发布后把按键请求替换为 `_gas.RequestApplyEffect(ExampleGasArchitecture.Damage, _actor, _actor)`。测试可自己调用 `EndFrame(step)` 与 `TryBeginFrame()`，并以事件、数值或 Tag 为断言，不绑定到编辑器画面帧数。

## 角色与 ASC

ASC（Ability System Component）是 **同一 Carrier 根实体上的战斗组件和缓冲**，不是另一个角色 ID，也不是给 GameObject 添加的 MonoBehaviour。

- **新角色**：先注册 `ICarrierService.RegisterType("example:hero")`，再 `RequestCreateGASCarrier(typeKey, ascId, go)`。两项回执依次对应创建与启用。`TryGetGASLevel`、`TryGetAttribute` 等到发布后再读。显式登记的 `0` 按表中定义创建；只有未登记的默认 `0` 才得到等级 `1` 的空角色。未知非零编号、缺失的属性集、标签、初始技能引用和可预检的非法逻辑都会使创建/启用请求直接 `Rejected`。若项目构造或参数回调在执行时抛错，启用操作为 `ValidationFailed`，不会残留初始技能或半个 ASC，但先前成功的创建操作不会自动回滚。
- **已有角色**：在**同一架构**内先通过 `ICarrierService.Submit` 创建并发布 Carrier，再 `RequestEnableGASCarrier(id, ascId, go)`，它保留原 Carrier ID、Trait 和根实体；重复启用返回 `Conflict`。不要把另一架构的整数 ID 传过来。[BattleRuntimeTests](../../Assets/Tests/ECSCarrier/BattleRuntimeTests.cs)还覆盖根实体复用、代次冲突和多 World 隔离。
- **表现绑定**：向创建或首次启用传入可选 `GameObject`，让捕获器按实体解析 Transform/Collider。未绑定也能做数值战斗；同一 World 内按绑定对象解析，不用 GameObject 名称查角色，也不把模型提供的 Carrier ID 当 `Entity.Index`。生产公开读取使用快照；不要在 MonoBehaviour 跨帧缓存 `EntityManager` 访问得到的缓冲或用它绕过请求写入。
- **下场**：停止提交该角色的新操作，调用 `RequestDestroyGASCarrier(id)` 并检查回执。运行时会解绑表现、回收能力与涉及该角色的已应用/待处理效果，包括以它为来源、仍挂在其他目标身上的效果。已经执行的即时伤害不会回滚。销毁 GameObject、UI 对象及宿主管理的对象池资源是宿主自己的工作。Carrier ID 可以复用，别让旧输入或 UI 持有可误用于新生角色的整数句柄。

## 属性、标签与 UI

### 建立和修改属性

在架构初始化时，用 `AttrSetDef` + `AttrInitDef` 登记完整属性集。`AscConfigData.AttrSetIds` 可以引用多套，配置创建时挂载全套；也可以在 ASC 发布后请求追加已登记属性集的字段子集：

```csharp
// 在已开帧时为已发布的 ASC 追加编号为 2 的新属性集；不覆盖同编号的旧属性集。
var attach = gas.RequestAttributeSet(actor, 2, new[]
{
    // 属性 Code 1 在所属集合内使用，初始为 50，上下限为 0 和 100；发布后再检查结果。
    new BattleAttributeDefinition(code: 1, initial: 50f, min: 0f, max: 100f)
});
```

此接口是**添加新集**，不是替换同编号集，也不是设置单个值。字段必须在定义中存在，未列出的字段不挂载；同编号集已挂载时，回执为校验失败。技能和效果引用 `(AttrSetCode, AttrCode)`，同一属性 Code 可在不同集内使用。GAS 保留基础值和重算规则，当前值复用 NF.ECS 数值槽，不通过按 Trait 类型的批次修改。`TryGetAttribute` 读取已发布的当前值，`false` 表示该角色或字段未发布或不存在；`QueryAttributeValue` 在缺失时返回 `0f`，不能区分缺失和零值。

### 用字符串写运行时标签，用 Code 接战斗配置

预设或战斗规则中使用的整数 Tag Code，在 `OnInit` 里以 `RegisterTagHierarchy(new TagHierarchyData { Tags = ... })` 注册为 `TagNode { Code = ..., Name = "state.control.stunned" }`。`base.OnInitialized()` 将正数 Code 映射到运行时标签键；Code 不得重复，需在启动前准备好，不能靠运行时添加字符串补齐缺失的战斗 Code。层级由点分键推导；规则若引用父级 Code，也要给父级注册编号。ASC 的 `Tags` 字段使用这套 Code，而不是 `ITagService.InternTag` 返回的运行时 ID。

```csharp
var carriers = gas.GetService<ICarrierService>();
var tags = gas.GetService<ITagService>();
// 用载体批次添加固定标签；它不是战斗配置中的数字 Code，也不是按来源授予。
var request = carriers.Submit(new[] { CarrierOperation.AddTag(actor, "state.control.stunned") });
// 等回执成功且快照发布后再读。移除固定标签用 CarrierOperation.RemoveTag。
// 只有子标签时，层级查询命中，精确查询不命中。
bool controlled = tags.HasTag(actor, "state.control");
bool hasOwnParentTag = tags.HasExactTag(actor, "state.control");
```

只有子标签时 `controlled` 是 `true`，`hasOwnParentTag` 是 `false`。还能用 `HasAllTags`、`HasAnyTag`、`HasNoneTags`、`GetTags` 和 `FindCarriersWithTags(new TagQuery(...))`。在 ECS 装配下，`ITagService.AddTag`、`RemoveTag` 等旧同步写方法不会应用变更。持续效果、激活中的技能可以分别以自己为来源挂同一个标签；移除其中一个来源不应删除其他来源仍授予的标签。`RemoveTag` 这里只移除固定标签。

### 订阅变化

- `RegisterEvent<GASAttributeChangedEvent>` 获取 Carrier ID、属性集、属性 Code、前后值。UI 第一次显示用 `TryGetAttribute` 初始化，不等变化事件再建 UI。一次发布如果包含多个逻辑步，事件的 `NewValue` 是该次变化的值，回调中的快照查询读的是整帧最终值。
- [`GASAttributeBindable`](../../Assets/NexusFramework.GAS/Binding/GASAttributeBindable.cs) 可把一个属性接到 Core `BindableProperty<float>`：先读当前值作为构造函数的 `defaultValue`，再 `Bind(gas)`，视图销毁时 `Unbind()` 并注销自己的 UI 订阅；不要重复 `Bind`。也可像 Demo 一样按快照主动刷新。
- 角色和 Tag 监听用 Core `CarrierDestroyedEvent`、`CarrierTagAddedEvent`、`CarrierTagRemovedEvent`；创建成功用回执。战斗桥接当前发 `GASAbilityActivatedEvent` 和 `GASAttributeChangedEvent`，不要仅因类型存在就订阅 `GASEffectAppliedEvent`、`GASCarrierCreatedEvent` 或 `GASCarrierDestroyedEvent` 并期待它们会发出。

## Ability：制作和触发技能

1. 用 `ConfigModel.RegisterAbility(code, AbilityComponentConfig[])` 存入定义。`MCConfAbilityLogic.AbilityLogicType` 必须与 `BattleTypes.Abilities.Register(key, logicType, parameterType)` 的键一致；建议编程式配置用 `Type.FullName`，表格要与实际注册名一致。配置 `Param` 用正确的 `XParam` 子类，不需要参数也显式传 `new XParamNone()`。`ConfAbilityBaseInfo` 可设技能等级，运行时的 Owner/Code 由授予请求决定。
2. 将 Code 写入 ASC 的 `AbilityIds` 作为初始技能，或用 `RequestGrantAbility(actor, code)` 动态授予。等回执成功后再启用按钮。当前动态授予不替你去重；别重复授予相同 Code，激活/结束/取消只命中首个同 Code 实例，移除会处理所有匹配实例。
3. `RequestActivateAbility(actor, code, parameter)` 可为非活跃技能覆盖其参数；不传不会自动恢复定义里的默认值。逻辑步先判断是否已激活、标签、消耗和冷却；`GASAbilityActivatedEvent` 只在判定通过时发出，`Success` 为 `true`，没有保证配对的失败事件，也不证明逻辑实际造成伤害。UI 若需要精确失败提示，需另实现业务反馈，不能把回执当失败原因诊断。
4. 用 `RequestEndAbility` 正常结束、`RequestCancelAbility` 中断、`RequestRemoveAbility` 撤销授予。结束和取消由战斗逻辑步处理，移除在执行操作时回收。自定义逻辑完成时可 `TryEndSelf()`；`ALApplyEffect` 不自动结束，下一次触发前要先结束并推进逻辑步。可用 `ActivateAbilityCommand` 从 Core Controller 转发无返回值的请求；需要回执时直接调用 `RequestActivateAbility`。

| 玩法需求 | 配置与约束 |
|---|---|
| 禁止沉默时施法，或只允许在某状态下施放 | `ConfAbilityActivationRequiredTags`、`ConfAbilityActivationBlockedTags` 都是 Tag requirement；用 `none` 表达禁止出现的标签，不要把字段误当成会自动反转的黑名单。 |
| 施法动画期间授予状态，互斥或打断其他技能 | `ConfAbilityActivationOwnedTags` 临时挂载，结束或取消时回收；用 `ConfAbilityAssetTags` 分类，再以 `ConfBlockAbilityWithTags` 阻挡匹配技能、`ConfCancelAbilityWithTags` 中断已激活的匹配技能。 |
| 检查并扣除法力 | `ConfAbilityCost.CostComponentConfigs` 放瞬时 Add/Minus Modifier；检查目标属性确实存在。判定成本**不等于扣费**：由逻辑运行 `TaskDoCost`，或将它安排到时间轴，例如在前摇完成时扣费。想防止同一逻辑步多次透支，优先在激活中执行扣费。 |
| 开始冷却并锁定同组技能 | `ConfAbilityCooldown.CooldownComponentConfigs` 放带 `ConfDuration` 和 `ConfEffectGrantedTags` 的效果；多技能可共享一个冷却 Tag。配置自身不会施加冷却，逻辑要运行 `TaskDoCooldown`。把它拖到时间轴后段意味着之前还没有这份冷却。 |

[生产回归用例](../../Assets/Tests/Runtime/ProductionGASRegressionTests.cs)演示同一逻辑步扣费、时间轴伤害、共享冷却 Tag 阻断以及回执发布后才能读取新数值。

### 时间轴：把前摇、作用帧和收尾编排在一起

向 `ConfigModel.RegisterTimelineAbility(id, new XParamTimeline(id, name, lifeTime, manualEndAbility, tracks))` 注册定义，再以 `MCConfAbilityLogic` 绑定 `ALTimeline` 和 `new XParamALTimelineID(id)`。每条 `Track` 下放 `TaskClipData`，`StartTime` 和 `EndTime` 都含在区间内，`StartTime == EndTime` 可做一次性动作；用 `BattleTypes.Tasks.Register(key, typeof(TaskType), typeof(TaskParam))` 绑定 `TaskType` 字符串及其参数。参数类型应与任务匹配；同一配置的 Task 可随技能重用。

- 内置 Task：`TaskApplyEffects` 捕获目标并施加效果，`TaskDoCost` 扣费，`TaskDoCooldown` 上冷却，`TaskPlayCue` 负责创建/播放和请求清理表现；`TaskDebug`、`TaskDoNothing` 便于调试或占位。
- 时钟和效果 `TimeUnit.Frame` 一样是 GAS 步数，不是 `Time.frameCount`。从相对帧 `0` 开始，卡顿补步不会跳过已跨过的片段。不要把片段终点放在 `LifeTime` 之后；默认播放到寿命会请求结束，`manualEndAbility: true` 则需要调用方结束。提前停止会走任务 `Dispose()`，应在里面清理自己产生的临时状态，不能只依赖 `OnFinish`。
- 直接对照 [ProductionGASRegressionTests.RegisterTimeline](../../Assets/Tests/Runtime/ProductionGASRegressionTests.cs) 将扣费、冷却和伤害放在第 `2` 个相对帧；它的测试按战斗步推进。生产宿主在授予前检查时间轴、任务、嵌套捕获器或 Cue 和引用的效果；缺失引用不会以跳过片段的方式继续授予。

## Effect：修改数值或维持状态

`ConfigModel.RegisterEffect(effectId, GameplayEffectComponentConfig[])` 定义效果。游戏层用 `RequestApplyEffect(effectId, target, source)`；`source = 0` 表示无来源，不等于自身。如果 MMC 或标签条件要读施法者，请明确传入其 ASC。`ApplyEffectCommand` 同样适合无需返回值的 Core Controller 转发。请求捕获独立效果配方，包括嵌套的修饰器、Cue、MMC 和子效果。修改提交时的原始对象不会改写在途命令。

| 效果规则 | 如何配置 |
|---|---|
| 立即伤害、治疗、消耗 | 不加 `ConfDuration`；用 `MCConfModifiers` 的 `ModifierSetting` 指向目标属性。`GEOperation` 有 `Add`、`Minus`、`Multiply`、`Divide`、`Override`；`Minus` 填正的减量。瞬时修改基础值，不会因倒计时撤回。 |
| 暂时强化、永久被动 | 加 `ConfDuration`；正数为持续步数，`-1` 表示永久，其他非正数不能通过预检，不等于瞬时。持续活跃时挂上 Modifier，失活或清除时撤掉该来源并重新计算。测定长度用 `TimeUnit.Frame`；虽有 `TimeUnit.Turn`，默认定时系统只推进 `Frame`，不要指望它自动走回合。 |
| 持续伤害或回蓝 | 持续效果内加 `ConfPeriod { Period = 5, GameplayEffectSettings = new[] { tickEffect } }`，`tickEffect` 是子效果的组件配置数组。按父效果的时间单位触发，只有活跃时触发；建议周期设正数，实际属性结果还需等待子效果执行和发布。 |
| 多次施加同一 Buff | `ConfStacking` 配置 `StackingCode`、`EffectStackType.AggregateByTarget` 或 `AggregateBySource`、`LimitCount`，并明确持续时间刷新、周期重置、到期全清/减层和溢出策略。不配置溢出效果也要将 `overflowEffects` 设为空数组。跨效果共享 Code 前要确认有意合并，参见 [G007 堆叠与到期](G007-gas-recipes.md#effect-recipes)。 |
| 效果分类、条件和驱散 | `ConfAssetTags` 用于分类；含 [I006](../implementations/I006-gas-effect-dispel-tags.md) 修复的工作区可用 `ConfRemoveEffectWithTags` 驱散目标已有的持续效果，匹配的是效果的资产和授予 Tag，支持父级匹配和 `all` / `any` / `none`。见 [G007 驱散配方](G007-gas-recipes.md#dispel-recipe)。应用要求、持续要求与免疫使用所属 World 的实时层级标签。`ConfApplicationCondition.tags` 作为额外的全部满足条件；免疫要求命中则拒绝施加。 |
| 给目标授予标签或临时技能 | `ConfEffectGrantedTags` 给活跃的持续效果挂来源标签。`MCConfGrantedAbility` 挂 `GrantedAbility[]`，每项填 `AbilityConfig`、`Level` 以及激活/失活/移除策略；适用于光环、形态等随效果授予的能力，不用宿主反复发 Grant。 |
| 播放表现 | 在对应阶段加 `ConfCueOnApply` 等，选择见 [Cue](#cue播放表现)。`ConfEffectBasicInfo` 可提供名称等元数据，不执行数值逻辑。 |

例如毒效果可以写成下面的组合（`healthTick` 即一份上文的瞬时减血配置）：

```csharp
config.RegisterEffect(poisonId, new GameplayEffectComponentConfig[]
{
    // 毒效果持续 30 个 GAS 逻辑步，不是 30 个画面帧。
    new ConfDuration { duration = 30, timeUnit = TimeUnit.Frame },
    // 活跃时每隔 5 步提交一次瞬时扣血子效果；毒结束不会还原已结算的伤害。
    new ConfPeriod { Period = 5, GameplayEffectSettings = new[] { healthTick } }
});
```

`RequestApplyEffect` 回执成功仅表示启动管线，不代表驱散命中了任何效果。下次开帧发布后查询有效 Tag；相关属性的重算可能还需要下一逻辑步及发布。公开 API 不返回可供单个效果撤销的实例句柄。持续消费、层数和应用条件不要靠 Cue 的播放与否判断。可读 [Demo Effect 配置](../../Assets/Demo/Architecture/DemoGameplayEffects.cs)、[Demo 技能中的中毒与堆叠](../../Assets/Demo/Architecture/DemoAbilities.cs)和[生产销毁回收用例](../../Assets/Tests/ECSCarrier/BattleRuntimeTests.cs)。

### MMC：用属性或参数算修饰量

`ModifierSetting.MMC` 用 `NexusFramework.GAS.ECS.MMCConfig`（可指定 `MmcType` 和 `MmcParameter`），不要误用供加载器保存类型名的 `NexusFramework.GAS.Config.MMCConfig`。

| 类型 | 使用方式 |
|---|---|
| `MMCNone` / 空 MMC 配置 | 用基础 `Magnitude`，例如固定扣 25。 |
| `MMCScalableFloat` + `MmcParaFloatScale` | 对基础量做线性缩放，例如 `new MmcParaFloatScale(k: 1.5f, b: 0f)`。 |
| `MMCAttributeBased` + `AttributeBasedMmcParam` | 用 `SetAttrSetCode`、`SetAttrCode`、`SetFromType`、`SetCaptureType`、`SetK`、`SetB` 指定从来源或目标的哪个属性取值，再算 `属性 × K + B`。`SnapShot` 首次计算时捕获；非快照在**计算发生时**重读，不应假设依赖属性变动会自动触发目标刷新。 |

自定义数值算法继承 `ModMagnitudeCalculationBase<T>`，在 `CalculateMagnitude(MmcContext, float)` 读取 Source/Target 等上下文，返回修饰量而不是绕开管线写 UI；需要时覆盖 `OnAdded` / `OnRemoved`。编程式 Modifier 可直接填 `typeof(...)`；按名称或生成器查找则通过 `BattleTypes.Mmcs.Register(key, logicType, paramType)`，跨程序集不要假设自动扫描。

## Cue：播放表现

Cue 只负责声音、特效、动画或调试，不放改变胜负的逻辑。效果的 Cue 配置用 **ECS** 的 `GameplayCueConfig`（`Type`、`XParam`），不是加载器 `Config.GameplayCueConfig`。效果可选 `ConfCueOnApply`、`ConfCueOnAdd`、`ConfCueOnActivate`、`ConfCueOnTick`、`ConfCueOnDeactivate`、`ConfCueOnRemove`；在应用、加入持续列表、有效、持续播放、失活或离场时使用相应配置。时间轴里也可通过 `TaskPlayCue` + `XParamCue` 在片段期间请求播放。

- 内置类型包括 `CueLog`/`CueLogging`（日志）、`CueMountPrefab`（挂载预制体）、`CuePlayAnimator`（Animator）和 `CuePlaySound`（音频）。[Demo Cues](../../Assets/Demo/Architecture/DemoCues.cs)展示日志和颜色表现。自定义 `GameplayCueBase<T>` 要有 public 无参构造：用 `OnAdd`/`OnActivate` 建立或启动表现，`OnTick` 更新，在 `OnDeactivate`、`OnRemove`、`OnDestroy` 做可重复的停止与资源回收。`OnPreview` 是 `UNITY_EDITOR` 专用钩子。
- `CueService` 维护本宿主的 `BattleTypes`。自定义 Cue 用 `BattleTypes.Cues.Register(key, typeof(MyCue), typeof(MyParam))` 注册，按精确名称查询 `GetCueType(key)` 与 `GetCueLogicParamType(key)`。数字 Code 查询不是运行时解析入口。
- 效果和时间轴 Cue 从技能所属 World 获取表现绑定。创建时未传 GameObject 或对象已销毁，解析结果可为空；不要因此重提伤害。单个根销毁时先回收持续表现再解绑，整个 World 退出时待回收结束统一解绑。内建 `CueHelper.TryPlayCueOnAsc` 会依据实时标签检查播放条件，旧 World 才回退固定标签缓冲。

## Targeting：确定命中谁

时间轴的 `TaskApplyEffects` 参数是 `XParamApplyEffects`：填写效果 ID，再调用 `SetCatcherType` 绑定捕获器注册键；有专用参数时同时设置 `Param`。例如对自己施加上文的 `poisonId`：

```csharp
// 这份捕获器只取施法者，不依赖场景对象，也不会锁定敌人。
var catcher = typeof(CatchSelf);
// 同时登记实现类型和参数类型；CatchSelf 无额外参数。
gas.BattleTypes.Catchers.Register(catcher.FullName, catcher, typeof(XParamNone));
// 任务参数指定要施加的效果，并通过相同注册键定位捕获器。
var taskParameter = new XParamApplyEffects(new[] { poisonId });
taskParameter.SetCatcherType(catcher.FullName);
// 将 taskParameter 设置到 TaskApplyEffects 对应的 TaskClipData.Parameter。
```

| 捕获器 | 结果与约束 |
|---|---|
| `CatchSelf` | 取施法者，无需场景对象。 |
| `CatchTarget` | 取调用方传入的 `mainTarget`。当前 `TaskApplyEffects` 固定把 Owner 传作 `mainTarget`，不会消费 `ALTimeline.SetAbilityTarget`，所以换成 `CatchTarget` 并不等于锁定敌人。外部已知目标 Carrier 时，可直接用 `RequestApplyEffect(effectId, enemy, caster)`；要保留施法判定，须由自己的技能/瞄准流程决定何时提交。 |
| `CatchAreaBox3D` | 用 `XParamCatchAreaBox3D` 配置世界/相对坐标、偏移、大小、旋转和 LayerMask。相对坐标的锚来自传入的 `mainTarget`（内置 Task 中即施法者）；只返回能按 Collider 所在 GameObject 解析到的实体。共享缓冲上限 64 个 Collider，内置逻辑不做去重、阵营过滤或父物体向上查找；绑定正确对象，自定义补齐筛选，必要时按角色去重。 |

要加入阵营、视线或伤害范围规则，可继承 `TargetCatcherBase<T>`、注册匹配键与参数类型，在 `CatchTargetsNonAlloc` 中填调用方的结果列表，用 `ResolveGameObject` / `ResolveEntity` 访问当前 World 的绑定。调用侧复用列表并用 `CatchTargetsNonAllocSafe` 清理上次结果。不要把未解析到表现当作数值角色已销毁。可对照[生产时间轴用例](../../Assets/Tests/Runtime/ProductionGASRegressionTests.cs)的 `CatchSelf` 注册。

## 扩展钩子

| 扩展点 | 生命周期与用法 |
|---|---|
| `AbilityLogicBase<T>` | 提供 public `(Entity ability, IArchitecture architecture)` 构造，手动向 `BattleTypes.Abilities.Register` 注册实现与参数配对；实现 `ActivateAbility`、`AbilityTick`、`EndAbility`、`CancelAbility`。对象跟技能实例走，结束/取消要重置临时状态。可用 `OwnerEntity`、`TryEndSelf()` 以及受保护的 `ApplyEffectToOwner(configs)`。包外的自定义实现不能调内部 `CreateGameplayEffectEntity` / `ApplyGameplayEffectTo` / `RemoveGameplayEffect`；对其他目标用内置 Task/捕获器或经公开请求排队。 |
| `AbilityTaskBase<T>` | 提供 public `(AbilityLogicBase logic)` 构造，在 `BattleTypes.Tasks` 注册任务与参数；覆写 `OnBegin`、`OnTick`、`OnFinish` 和需要的 `Dispose()`。生成器也使用这条配对记录。参数以及计时状态不能假设每次播放都是全新实例。 |
| `AbilityComponentConfig` / `GameplayEffectComponentConfig` | 覆写 `LoadToGameplayAbilityEntity` / `LoadToGameplayEffectEntity` 写入组件。类似 [Demo 的效果配置](../../Assets/Demo/Architecture/DemoGameplayEffects.cs)，优先组合现有组件；仅附一个自定义 ECS 组件不会让调度器自动执行它。避免在配置加载期间访问 UI 或保存属于 World 的临时对象。 |
| `XParam`、`BeanField` / `BeanPolymorphicField` | 对运行时参数保持稳定类型和 setter；需要表格接入时按生成器约定声明字段和多态关系。Editor 的 `DecodeExcelData` / `EncodeExcelData` 不等于运行时 JSON 自动反序列化。 |
| `IAbilityWorldService` / `BattleRuntime` | 留给 ECS 内部扩展、诊断或单独装配战斗宿主；`BattleRuntime.Install` 每个运行时只调一次，`GASArchitecture` 已负责安装。不要另建映射服务或自行驱动它的系统组来代替 `EndFrame`。 |

## 宿主类型与配置生命周期

`gas.BattleTypes` 和 `gas.GetService<CueService>().Types` 是同一个目录。启动时从 ECS、GAS 与宿主所在程序集扫描闭合泛型逻辑，全名可用，短名仅在类别内唯一时自动登记。项目也可在 `OnInit` 显式注册名称。不同架构可以给同一个键绑定不同的实现与参数；同一目录同键同值可重复登记，冲突会抛 `InvalidOperationException`。关闭一个宿主不会清空另一个目录。

```csharp
// 在 GASArchitecture 子类的 OnInit() 里，先调用 base.OnInit()。
BattleTypes.Abilities.Register("demo.log", typeof(ALDebugLog), typeof(XParamString));
BattleTypes.Tasks.Register("demo.debug", typeof(TaskDebug), typeof(XParamString));
BattleTypes.Mmcs.Register("demo.scale", typeof(MMCScalableFloat), typeof(MmcParaFloatScale));
BattleTypes.Catchers.Register("demo.self", typeof(CatchSelf), typeof(XParamNone));
var json = new JsonConfigLoader(BattleTypes);
var definition = json.ParseAbility(@"{""Code"":9,""Type"":""demo.log"",""Value"":""ready""}");
if (definition == null) throw new System.InvalidOperationException("Invalid log ability.");
GetModel<ConfigModel>().RegisterAbility(9, definition);
```

| 数据 | 什么时候生效 |
|---|---|
| `RegisterTagHierarchy`、`RegisterAttrSetDef` | 在 `OnInit()` 完成。`base.OnInitialized()` 安装后再写会抛 `InvalidOperationException`，不能通过改模型改变已编译的地址。 |
| `RegisterAscConfig`、`RegisterAbility`、`RegisterEffect`、`RegisterTimelineAbility` | 生产模型复制输入与读取结果。显式替换只影响之后的请求；已授予的内建时间轴与 `ALApplyEffect` 持有提交时捕获的效果，重新授予才使用新配方。 |
| 激活输入与组件参数 | 提交时复制。`XParam` 及自定义组件保持纯数据，只用支持的值、数组、`List<T>` 与嵌套参数；不带服务、委托、循环引用或运行中实体。Unity 对象引用没有被克隆，资源仍由项目管理。 |

生产目录缺键不会回退到其他 World。无参 `JsonConfigLoader()`、`LubanConfigLoader()` 和未注入目录的旧 World 仅为显式静态注册保留；旧加载器在转换时捕获静态技能配对。新工程应传本宿主的 `BattleTypes`，不要在多宿主间共享加载器。

## 存档与读档

帧快照用来发布**当前可读状态**，不是保存文件。当前 GAS 接入没有一键序列化/恢复整个 World 的 API；`GASEntityTrait.GasEntityRaw`、Carrier ID、`Entity`、回执序号都不是可跨进程使用的存档身份。Core 的序列化能力也不代表能还原活跃技能、堆叠、效果周期、冷却、Cue 或时间轴进度。

建议由宿主为角色定义稳定键和存档字段，只在快照发布后取样；保存角色预设、业务进度以及确实需要的资源/标签，不把带 Buff 的 `CurrentValue` 直接当基础值持久化。加载时先注册配置，再通过创建/启用请求重建角色，等回执发布后建立「存档键 → 新 Carrier ID」映射；再分批恢复宿主状态、动态属性/标签、授予技能，并让 UI 从最终快照首次初始化。如果需要续接剩余持续时间或某个时间轴片段，由项目另存语义数据并自行恢复；无法复现的临时战斗状态应明确重置。不要在读档时重放曾经执行的瞬时损伤来恢复副作用。一般 Carrier 和 Trait 的接入见 [Core 指南](G002-core-quickstart.md)。

## 配置生成与工具

- **代码配置**：通过 `GetModel<ConfigModel>()` 的 `RegisterAscConfig`、`RegisterAttrSetDef`、`RegisterTagHierarchy`、`RegisterAbility`、`RegisterEffect`、`RegisterTimelineAbility` 等注册。`RegisterCues` / `RegisterMmcs` 将加载器结果存入配置模型，Cue/MMC 的配置数组索引不等同于 Runtime 类型注册。默认 [`JsonConfigLoader`](../../Assets/NexusFramework.GAS/Config/JsonConfigLoader.cs) 支持文件读取、单 `TagNode` 和下列单对象子集，不加载完整 Luban 表。ASC、属性集和时间轴查询仍返回 `null`。
- **表格与项目加载器**：按 [G004 Luban 工作流](G004-luban-workflow.md)校验并导出表类和数据，随后运行 `NF.GAS > Generate > LubanConfigLoader` 生成桥接，不能只跑 Luban 就停。宿主可覆写 `CreateConfigLoader()` 返回 `new LubanConfigLoader(BattleTypes)`；把表转换并注册到 `ConfigModel` 的步骤放在组件初始化后、`base.OnInitialized()` 安装战斗与 Tag 映射前。先注册好转换依赖的逻辑、Task、Catcher、Cue 和 MMC 类型。仓库生成表中的部分逻辑只存在配置类型，不等于有运行时实现。
- **可选 NF.Config**：合并基础与覆盖包后调用 `GasTableConfiguration.ReadCombat`，投影和项目 Cue 映射见 [官方表格接入](../implementations/gas-config-onboarding-official.md)。在 `OnInit()` 调用 `snapshot.InstallDuringInitialization(this)`，用 `TryGetAscId` / `TryGetAbilityId` 取得当前快照编号；持久化使用来源的命名空间字符串键。无需让 GAS 直接依赖 NF.Config。
- **编辑器**：`NF.GAS > Settings` 设置表工程和输出位置；`NF.GAS > 导出 Luban JSON 表` 走项目配置的导出流程。不要手改生成文件或把项目外的工具路径当作 UPM 包自带内容。`GeneralGasChoiceHelper.AttrSets` 等仍可能是占位，查配置以 `ConfigModel` 和源表为准。反射创建类型的方案应自行验证目标构建（含 IL2CPP/裁剪），Editor 可见不代表 Player 中保留。

### 默认 JSON 单条格式

每次只解析一个对象，字段顺序不限，大小写敏感。示例中的 `Type` 是宿主预注册的键，不是 CLR 类型名。

| 入口 | 单文件示例 | 运行时含义 |
|---|---|---|
| `ParseGameplayEffect` | `{"DurationFrames":30,"GrantedTag":200}` | 按帧持续，授予一个已映射的 Tag。两项均为正 Int32。 |
| `ParseAbility` | `{"Code":9,"Type":"demo.log","Value":"ready"}` | 正 Int32 技能码、等级 0。用 `BattleTypes.Abilities.Register` 成对注册 `ALDebugLog` 和 `XParamString`。 |
| `ParseGameplayCue` | `{"Type":"demo.cue","Value":1.5}` | 用 `BattleTypes.Cues.Register` 注册具有公开无参构造器的 Cue 和 `XParamFloat`。无标签限制。 |
| `ParseMmc` | `{"Type":"demo.scale","K":2,"B":-1}` | 用 `BattleTypes.Mmcs.Register` 注册 `MMCScalableFloat` 和 `MmcParaFloatScale`，输入 4 得 7。 |

技能和 Cue 的 `Value` 依参数注册而定：`XParamNone` 必须省略，`XParamString` 用非空白字符串，`XParamFloat` 用有限数值。`K/B` 也必须是有限单精度数值。整条输入最长 4096 个 UTF-16 代码单元，容器最多六层，不接受字符串转义、空数组、重复或额外字段。未注册、不支持或非法的输入，技能和效果返回 `null`，Cue 和 MMC 返回默认结构体（类型名为空）。解析器通过工厂查询注册，不按字符串动态加载类型。有效 Cue 和 MMC 返回注册名与 `Param`，不是 ECS 运行时实例。

`ConfigModel.LoadEffect` / `LoadAbility` 与对应目录入口逐文件更新：缺文件、空白内容、解析返回空数组、`null` 或含空组件的数组均保留旧值。读取或解析抛出的异常仍向上传递，不提供整目录回滚。技能基础组件的 `Code` 与注册 ID（目录模式为文件名）不一致时也保留旧值。直接调用 `RegisterAbility`、`RegisterEffect` 仍允许显式覆盖为空。

#### 组合配置

```json
{
  "Code": 9, "Type": "demo.cast", "Level": 1,
  "Cost": {"Modifiers": [{"AttrSetCode": 1, "AttrCode": 2, "Operation": "Minus", "Magnitude": 5}]},
  "Cooldown": {"DurationFrames": 30, "GrantedTags": [200]}
}
```

`demo.cast` 须注册为使用 `XParamNone` 的技能逻辑，且激活时主动执行 `TaskDoCost`、`TaskDoCooldown`。`Level` 可省略，默认 0。`Cost` 仅接受瞬时、正数、不同属性的 `Minus` 修改器，不带 MMC。`Cooldown` 只接受正帧数与授予标签。任一子项非法会拒绝整条技能。技能还可组合 `AssetTags`、`ActivationOwnedTags`、`ActivationRequiredTags`、`ActivationBlockedTags`、`CancelAbilityWithTags`、`BlockAbilityWithTags`。`ActivationBlockedTags` 映射到 `none`，任一匹配即阻挡；不限制时省略。技能间阻挡和取消用对方资产标签作为实际值，父级查询可匹配子标签，反向不成立。

```json
{
  "Modifiers": [{"AttrSetCode": 1, "AttrCode": 2, "Operation": "Add", "Magnitude": 4,
                 "MMC": {"Type": "demo.scale", "K": 2, "B": -1}}],
  "CueOnApply": [{"Type": "demo.cue", "Value": 1.5}]
}
```

效果至少含授予标签、`Modifiers` 或 `CueOnApply` 之一。省略 `DurationFrames` 表示瞬时；仅持续效果可用 `GrantedTag` 或 `GrantedTags`（二选一）、`OngoingRequiredTags`、`ImmunityTags`。两类效果均可带 `AssetTags`、`ApplicationRequiredTags`。标签数组为不重复的正整数，条件数组按全部匹配处理。修改器使用正整数属性集码和属性码，操作为 `Add`、`Minus`、`Multiply`、`Divide` 或 `Override`；`Divide` 禁用零除数和 MMC。内联 Cue/MMC 通过公开注册表转成 ECS 配置；独立解析的结果仍由宿主注册。

以上是固定组件组合，不覆盖周期、堆叠、授予技能、时间轴或自定义组件；这些场景使用编程式配置或 Luban。

## 排查顺序

1. **创建没返回角色**：先确认三包组合、类型注册和 `TryBeginFrame`/`EndFrame` 是否配对，再看创建和启用两项回执。等级 `1` 但没属性和技能时检查预设、属性集与技能的引用编号。
2. **能提交但不出招**：先查回执、下一次开帧和战斗步；再核对逻辑注册键、参数、是否仍活跃、消耗、冷却 Tag 和激活规则。
3. **出招但数值不动**：确认目标 ASC 与属性存在、效果没被免疫，区分即时基础值与持续当前值，再等下一次发布；时间轴片段和周期效果可能还没执行。
4. **数值变了但表现没播**：查捕获器与 Collider 绑定、Cue 的类型/参数和当前 World 的绑定；不要为了让表现播放而重复提交伤害效果。
