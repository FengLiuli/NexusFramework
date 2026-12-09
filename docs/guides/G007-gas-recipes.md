# G007 GAS 战斗配方：时间轴、持续效果与视图

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [有消耗和共享冷却的时间轴技能](#timeline-recipe) | 已完成 | 未发布工作区：[T008](../tests/T008-developer-guides.md)复验扣费、冷却阻断与重试。 |
| [可到期、可按 Tag 驱散的堆叠效果](#effect-recipes) | 已完成 | 未发布工作区：[T008](../tests/T008-developer-guides.md)验证自然到期；[T009](../tests/T009-gas-effect-dispel-tags.md)验证驱散及其他来源保留。 |
| [用发布数据驱动视图](#presentation-recipe) | 正在进行 | 按 `TryGetAttribute` / `GASAttributeChangedEvent` 核对；未进行场景交互验收。 |

**前置条件：** 已完成 [G003 的 HP 示例](G003-gas-quickstart.md#最小闭环按-space-扣-25-hp)，使用G001 中配套的 Core `2.1.2`、ECS `0.1.0-pre.1` 与 GAS `2.1.2`。这里在 `ExampleGasArchitecture.OnInit()` 的程序配置上扩展；代码块标明放置位置，不使用已发布 GAS `2.1.0` 的服务 API，也不需要 Luban。

<a id="timeline-recipe"></a>

## 1. 做两个共享冷却的时间轴技能

目标：前两步不改数值，第 2 个相对逻辑帧扣 `7 MP`、对自身减 `25 HP`，并挂一个持续 `20` 个逻辑步的共享冷却 Tag。第二个技能复用同一条时间轴和冷却；有足够 MP 时，也应在冷却 Tag 有效期间被阻挡。这里用 `CatchSelf` 验证管线，**不是锁敌攻击**。

1. 在 `ExampleGasArchitecture` 加入下列方法，为文件增加 `using System.Collections.Generic;`。将 `RegisterTimedHit(config);` 放在 `OnInit()` 末尾，即 G003 已注册基础属性、伤害效果和 ASC 预设之后。删除 G003 中原来注册 `ALApplyEffect` 和 `Hit` 的代码：`RegisterTimedHit` 负责注册两份技能定义，保留 `Damage` 效果和 ASC 预设。
2. 在原 `Stats` 属性集中加 `new AttrInitDef { Code = Mana, InitValue = 30f, UseMinValue = true, MinValue = 0f }`；在原 ASC 的 `AbilityIds` 添加 `SecondHit`。如果项目已有 Tag 层级，把节点合并进原数组，`RegisterTagHierarchy` 不是增量添加。

```csharp
// 为已有属性集增加法力，并定义第二技能、共享时间轴和冷却 Tag 的配置编号。
public const int Mana = 2, SecondHit = 12, CastTimeline = 31, CooldownTag = 41;
public const string CooldownKey = "example.cooldown.hit";

private static void RegisterTimedHit(ConfigModel config)
{
    // 启动前把数字 Code 映射到查询用的字符串键；已有节点时应合并到同一份定义。
    config.RegisterTagHierarchy(new TagHierarchyData
    {
        Tags = new[] { new TagNode { Code = CooldownTag, Name = CooldownKey } }
    });

    // 把扣费、冷却和命中安排在同一轨道，三者都由第 2 个相对逻辑帧的任务实际执行。
    var track = new Track { Name = "Cast" };
    AddClip<TaskDoCost>(new XParamNone());
    AddClip<TaskDoCooldown>(new XParamNone());
    // 用自身作为固定目标来验收数值链路，不依赖 Collider 或敌人选择。
    var target = typeof(CatchSelf);
    TargetCatcherHelper.RegisterTargetCatcher(target.FullName, target, typeof(XParamNone));
    var damage = new XParamApplyEffects(new[] { Damage });
    damage.SetCatcherType(target.FullName);
    AddClip<TaskApplyEffects>(damage);
    // 时间轴持续 12 个逻辑步；manualEndAbility 为 false 时，播放到寿命会请求正常结束。
    config.RegisterTimelineAbility(CastTimeline,
        new XParamTimeline(CastTimeline, "Cast", 12, false, new List<Track> { track }));

    var logic = typeof(ALTimeline);
    AbilityLogicFactory.Register(logic.FullName, logic);
    // 两个技能 Code 各自授予，但引用同一条时间轴，并以同一个 Tag 计冷却。
    RegisterAbility(Hit);
    RegisterAbility(SecondHit);

    void AddClip<T>(XParam parameter) where T : AbilityTaskBase
    {
        var task = typeof(T);
        // 按片段中使用的完整类型名注册任务，否则时间轴无法创建对应任务。
        AbilityLogicFactory.RegisterAbilityTask(task.FullName, task);
        track.TaskClips.Add(new TaskClipData
        {
            Name = task.Name, TaskType = task.FullName,
            // 起止相等表示一次性片段；这里的 2 是相对逻辑帧，不是按键后的画面帧数。
            StartTime = 2, EndTime = 2, Parameter = parameter
        });
    }

    void RegisterAbility(int code)
    {
        config.RegisterAbility(code, new AbilityComponentConfig[]
        {
            new ConfAbilityBaseInfo { Code = code, Level = 1 },
            new MCConfAbilityLogic
            {
                AbilityLogicType = logic.FullName, Param = new XParamALTimelineID(CastTimeline)
            },
            // 这项配置用于激活前检查法力；实际扣除由上面的 TaskDoCost 执行。
            new ConfAbilityCost
            {
                CostComponentConfigs = new GameplayEffectComponentConfig[]
                {
                    new MCConfModifiers
                    {
                        modifierSettings = new[] { new ModifierSetting
                        {
                            AttrSetCode = Stats, AttrCode = Mana, Magnitude = 7f,
                            // 使用正数 7 作为减量；空的运行时 MMC 配置表示使用固定量。
                            Operation = GEOperation.Minus, MMC = new NexusFramework.GAS.ECS.MMCConfig()
                        } }
                    }
                }
            },
            // 两个技能用同一冷却 Tag 阻止后续激活；冷却不会在登记配置时自动开始。
            new ConfAbilityCooldown
            {
                Cooldown = 20,
                CooldownComponentConfigs = new GameplayEffectComponentConfig[]
                {
                    // TaskDoCooldown 施加一个持续 20 步的效果，在其活跃期间授予冷却 Tag。
                    new ConfDuration { duration = 20, timeUnit = TimeUnit.Frame },
                    new ConfEffectGrantedTags { tags = new[] { CooldownTag } }
                }
            }
        });
    }
}
```

3. 先照原示例激活 `Hit`。若用测试宿主，可覆盖 `BattleFixedStep => 0.125f`，逐步执行 `EndFrame(0.125f)` → `TryBeginFrame()`；需要发布结构但不推进计时时用 `EndFrame(0f)`。不要通过逐帧点击 Play/Pause 或只看画面上的时间推断逻辑步。
4. 以**发布后的**属性、Tag 和事件验收：初始 `HP=100`、`MP=30`；第一次激活事件不等于扣费；第 2 个相对帧后发布 `HP=75`、`MP=23`，且 `HasExactTag(actor, CooldownKey)` 为 `true`。冷却仍有效时请求 `SecondHit`，回执项可以成功，但不应新增其激活事件，也不再改变资源。Tag 到期后重试，应能激活，越过第 2 个相对帧并发布后再读到 `HP=50`、`MP=16`。

成本/冷却在**激活**时检查、在配置的片段才执行。如果两个请求都落在首次扣费之前，可同时通过检查；若不允许同时施放，把扣费和冷却放到激活阶段，或设置施法期间的互斥 Tag。`ConfAbilityCooldown.Cooldown` 不能代替 `ConfDuration` 和冷却 Tag。参见[生产回归](../../Assets/Tests/Runtime/ProductionGASRegressionTests.cs)对前摇、同逻辑步消耗和共享冷却的断言。

<a id="effect-recipes"></a>

## 2. 做一个会到期的两层状态

这里用**效果资产 Tag**分类，用**授予 Tag**表达角色生效状态，两者不是同一个键。在原启动代码中把 `TagNode { Code = 42, Name = "example.effect.mark" }` 和 `TagNode { Code = 43, Name = "example.state.marked" }` 合并到 `TagHierarchyData.Tags`。随后在 `OnInit()` 注册下列效果，编号不要在项目内重复。

```csharp
// 效果编号用于提交施加请求；下面两个 Tag 编号分别用于效果分类和角色状态。
const int markEffect = 22;
const int markAsset = 42, markedState = 43;
config.RegisterEffect(markEffect, new GameplayEffectComponentConfig[]
{
    // 给标记设置有限寿命，不驱散时也会按 GAS 逻辑步到期。
    new ConfDuration { duration = 60, timeUnit = TimeUnit.Frame },
    // 资产 Tag 给驱散筛选用，不会自动挂到角色；授予 Tag 才随状态生效。
    new ConfAssetTags { tags = new[] { markAsset } },
    new ConfEffectGrantedTags { tags = new[] { markedState } },
    new ConfStacking
    {
        // 同一目标上相同堆叠键的效果合并，最多两层；成功施加会刷新持续时间。
        StackingCode = markEffect,
        StackType = EffectStackType.AggregateByTarget,
        LimitCount = 2,
        EffectDurationRefreshPolicy = EffectDurationRefreshPolicy.RefreshOnSuccessfulApplication,
        EffectPeriodResetPolicy = EffectPeriodResetPolicy.NeverRefresh,
        // 自然到期清掉整栈；达到上限后拒绝额外施加。本例没有溢出效果，仍显式传空数组。
        EffectExpirationPolicy = EffectExpirationPolicy.ClearEntireStack,
        denyOverflowApplication = true,
        overflowEffects = System.Array.Empty<GameplayEffectComponentConfig[]>()
    }
});
```

- 在已开帧且角色已发布时提交 `RequestApplyEffect(22, target, source)`，推进并等下一次发布。目标匹配 `example.state.marked`，**不应**因为资产 Tag 自动匹配 `example.effect.mark`。可再提交一轮；`AggregateByTarget` 在同目标上合并，改为 `AggregateBySource` 则按来源分组。没有溢出效果也要显式传空数组，不能让 `overflowEffects` 为 `null`。
- 不再施加效果，逐步推进超过最后一次有效施加的 `60` 个逻辑步并发布。在无其他来源时 `example.state.marked` 应消失；若另有固定挂载或不同来源授予，仍应匹配。现在没有公共层数查询；最终 Tag 只能验收有效状态，不能从一次 Tag 添加推断堆叠层数。
- 想做中毒：为持续效果加 `ConfPeriod`，把瞬时减血配置作为周期子效果，见 [G003 的周期配置](G003-gas-quickstart.md#effect修改数值或维持状态)。先验证正常跳伤，再验证到期后停止新增跳伤；已结算的伤害不会撤回。

<a id="dispel-recipe"></a>

### 在到期前按 Tag 驱散

适用于包含 [I006](../implementations/I006-gas-effect-dispel-tags.md) 修复的工作区。在同一个 `OnInit()` 注册一个独立的**瞬时**驱散效果，不加 `ConfDuration`：

```csharp
// 驱散使用独立的瞬时效果编号；故意不配置 ConfDuration，不把驱散本身挂成持续状态。
const int dispelEffect = 23;
config.RegisterEffect(dispelEffect, new GameplayEffectComponentConfig[]
{
    // 匹配目标已有、带 markAsset 的效果并移除整份；不要填空条件，否则会匹配所有候选。
    new ConfRemoveEffectWithTags { all = new[] { markAsset } }
});
```

1. 先施加标记，等发布后确认目标有 `example.state.marked`。然后在已开帧时提交 `RequestApplyEffect(23, target, source)`，推进战斗步并发布。驱散筛选的是目标**已有**的持续效果；要可靠地先上标记再驱散，请等标记发布后再提交；同一步新施加的效果不会被这次驱散选中，也不会并入已被选中的旧栈。
2. 使用 `all` 要求每个 Tag 都命中，`any` 要求任一命中，`none` 排除带这些 Tag 的效果。标签匹配合并考虑每个效果的资产和授予 Tag，查询父标签可命中子标签；仅挂在角色身上的标签不会让效果匹配。至少填写一个明确的条件：**空条件匹配全部候选效果**。
3. 成功回执不代表有命中。对本例，目标没有其他同名来源时 `example.state.marked` 应消失；有固定挂载或另一个未命中的来源时则保留。移除的是整份匹配效果（包括其堆叠），不是减一层；已结算的瞬时伤害不会撤回。属性重算可能晚一个逻辑步，用后续发布的属性值确认修饰已撤销。

<a id="presentation-recipe"></a>

## 3. 让 UI 只显示当前已发布的结果

1. 创建或启用 ASC 的回执成功后，用 `TryGetAttribute(actor, set, hp, out value)` 初始化血条。若先订阅再创建，也不要省略首读；初始值不保证发送变化事件。
2. 在视图启用时订阅 `GASAttributeChangedEvent`，按角色、属性集和属性 Code 过滤；单次发布可以包含多步事件。需要一帧只绘制一次时，回调只标记脏，宿主在 `TryBeginFrame()` 返回后统一从快照读取最终值。做浮动伤害数字可使用单个事件的前后值，不能用一次最终值差代替所有中间变化。
3. `GASAbilityActivatedEvent` 适合做已激活的输入反馈，不是命中、扣费、或攻击落地事件。用对应属性/状态更新或自有业务事件区分这些阶段。需要空间命中时，用 [Targeting](G003-gas-quickstart.md#targeting确定命中谁) 验证 Collider 绑定和目标规则后再接播放。
4. 角色下场或视图解绑时注销监听、丢弃旧 Carrier ID，再销毁 GameObject 或归还对象池。不要让池化视图沿用旧订阅。必须用 Cue 时先用 `CueLog` 核对阶段，再接具体预制体或动画；[内置 Cue 接线限制](G003-gas-quickstart.md#cue播放表现)仍有效，不应通过改 ECS 内部组件来修补 UI。
