# IS002 GAS 与 Demo 已知问题

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [计时器初始化依赖 World 就绪](#计时器初始化依赖-world-就绪) | 未开始 | 静态核对 `TimerService` 和 `WorldService`；R012 暂不修复，未运行逆序启动测试。 |
| [销毁 ASC 不级联](#销毁-asc-不级联) | 未开始 | `43649f9`，源码确认清理范围，整角色销毁未复测。 |
| [Demo 与属性绑定订阅类型不一致](#事件订阅与转发不一致) | 生产路径已验证 | [T024](../tests/T024-p004-integration.md) 场景事件通过；[T025](../tests/T025-p004-binding-cue-bridge.md) 补证绑定初值、重绑与解绑。 |
| [Demo 技能参数与输出不一致](#demo-技能参数与输出不一致) | 已合入，重施法另验 | `f70b89b` 已含技能注册、空参数和火球扣费修复；真实场景 Play Mode 及 GAS/ECS EditMode 241/241 通过，见 [P004](../plans/P004-known-issues-closure.md#复核结果与下一批入口)。 |
| [默认配置和编辑辅助占位](#默认配置与编辑辅助) | 部分已验 | 四类扁平 JSON、属性选项与 Cue 参数查询已通过专项；单文件与目录重载保护均已通过，数字类型码缺契约。 |
| [GAS 缺少自有空表与官方 Config 接入](#gas-config-onboarding) | 11 表工作区已验 | [独立宿主](../tests/gas-config-onboarding-official.md) 验证空表生成、真实合并、时间轴和效果。 |
| [效果附加条件与免疫 Cue](#附加施加条件与免疫-cue) | 附加条件已验 | 工作区附加条件 6/6；专用免疫 Cue 仍待裁决。 |
| [工作区普通 Cue 播放条件仍用旧 Tag 缓冲](#工作区普通-cue-播放条件仍用旧-tag-缓冲) | 已合入并联验 | [专项验收](../tests/gas-cue-tag-conditions.md)：修复前生产父级要求无法命中；修复后 GAS/ECS EditMode 242/242。 |
| [工作区快照的按 Tag 驱散失效](#snapshot-dispel) | 已完成 | 未发布工作区：[I006 修复](../implementations/I006-gas-effect-dispel-tags.md) · [T009 复测](../tests/T009-gas-effect-dispel-tags.md)。 |
| [工作区效果施加、免疫与持续条件仍用旧 Tag 查询](#snapshot-effect-tag-conditions) | 已修复 | 未发布工作区：[专项对照](../tests/gas-effect-tag-conditions-baseline.md)与 [T023 联验](../tests/T023-is004-gas-config-integration.md)均已通过。 |

## 范围

- NF.GAS → Carrier、Tag 与桥接 → GASArchitecture
- NF.GAS → Cue 与事件 → EventBridgeService、GASAttributeBindable
- NF.GAS → 配置与代码生成 → JsonConfigLoader、GeneralGasChoiceHelper
- NF.GAS → Effect、Attribute 与 MMC → WorldService

## 计时器初始化依赖 World 就绪

[TimerService.OnInit](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/Services/TimerService.cs#L11) 直接用 `WorldService.EntityManager` 建立计时器单例，而该属性由 [WorldService.OnInit](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/Services/WorldService.cs#L15) 设置。若计时器先初始化，即使两个服务都已注册，也可能启动失败。[R012](../requirements/R012-core-service-composition.md#gas-装配适配) 保留 GAS 现有的 [World → Timer 注册顺序](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/GASArchitecture.cs#L33) 作为暂行措施，不把注册顺序视为 Core 的初始化保证。本项暂不修复，未运行逆序启动测试。

## 销毁 ASC 不级联

预期整角色移除后不再有指向旧 ASC 的活动请求。[DestroyGASCarrier](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/GASArchitecture.cs#L152) 只清理映射、ASC 自身属性数组和 ASC/Carrier；独立的 Ability/Effect 实体没有在此路径剥离。[激活系统](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/ECS/System/Ability/STryActivateAbility.cs#L90) 随后仍可能访问旧 Owner。宿主应先停发请求并确认附属实体已清理，不把调用该方法或编辑器分项测试当作整角色回收保证。

## 事件订阅与转发不一致

历史版本 `43649f9` 中的转发类型差异不再适用于现行生产宿主。真实场景已验证激活与属性事件；[GASAttributeBindable](../../Assets/NexusFramework.GAS/Binding/GASAttributeBindable.cs) 另有绑定后初值未同步、重复绑定遗留订阅的问题。现已从已发布快照取初值，重绑时退订旧宿主。独立验证见 [T025](../tests/T025-p004-binding-cue-bridge.md)。

## Demo 技能参数与输出不一致

[EmberheartDemo](../../Assets/Demo/Scenes/EmberheartDemo.unity) 的历史报告显示火球后玩家 HP 为 450、MP 仍为 200，敌人 HP 为 500；授予演示技能还报参数为空。历史记录见 [T005](../tests/T005-project-verification.md#d015-验证记录) 和 [T006](../tests/T006-core-service-composition-fix.md#m4-verification)。

在 `a2cbd4e` 的独立工作树复现后，Demo 已显式注册四个技能逻辑、补齐 `XParamNone`、通过现有 `TaskDoCost` 执行火球扣费。真实场景 Play Mode 确认一次请求只激活一次，玩家 HP 500 → 450、MP 200 → 170，敌人 HP 保持 500；29 MP 时不会成功激活。保留了现有自伤目标语义。结果见 [P004](../plans/P004-known-issues-closure.md#复核结果与下一批入口)；首次施法修复已合入，重复施法补丁另见 [T024](../tests/T024-p004-integration.md)，属性绑定的初值与重绑生命周期不由此结项。

## 默认配置与编辑辅助

默认 [JsonConfigLoader](../../Assets/NexusFramework.GAS/Config/JsonConfigLoader.cs) 只提供部分能力，不能通用导入 Ability、Effect、Cue 或 MMC。可用 [GAS 接入指南](../guides/G003-gas-quickstart.md) 的编程式配置，或按 [Luban 指南](../guides/G004-luban-workflow.md) 使用生成的桥接。

**2026-12-13 属性选项。** 仓库内未发现 `AttrSets` / `Attrs` 的编辑器调用点。[GeneralGasChoiceHelper](../../Assets/NexusFramework.GAS/Config/GeneralGasChoiceHelper.cs) 新增显式传入 `ConfigModel` 的重载，按 [GASArchitecture](../../Assets/NexusFramework.GAS/GASArchitecture.cs#L48) 的 `AttrSetCode` 和属性 `Code` 返回排序去重的整数选项，而非注册行 ID。定义不含名称，文本显示原码。每次从 [模型](../../Assets/NexusFramework.GAS/Models/ConfigModel.cs#L85) 读取，不缓存宿主；覆盖注册、关闭清空后下次查询立即生效。无宿主的旧入口仍为空，重复集码不混合属性。

**Cue 类型查询。** [CueService](../../Assets/NexusFramework.GAS/Services/CueService.cs) 的扫描和手工注册均写入本架构的 `CueTypes`。同一表内重复注册相同映射有效，不同映射抛出 `InvalidOperationException`，不覆盖旧值。按逻辑 `Type` 反查支持别名，多个不同参数类型返回 `null`。初始化扫描失败或服务关闭时仅移除本表，旧引用不能再注册。

**兼容边界。** [CueHelper](../../Assets/NexusFramework.ECS/Battle/Execution/Cue/CueHelper.cs) 的静态直接注册仍为进程级，不随宿主关闭。`XParamCue`、默认 JSON 和生成桥接未传宿主；按名称查询只有在所有命中项的逻辑和参数类型均一致时才返回结果，否则返回 `null`，名称列表也排除冲突。需要区分同名实现时须显式查询所属服务的 `CueTypes`，不能由无宿主入口猜测。未发现数字类型码调用或映射契约，Cue 配置数组下标不是类型码；`GetCueTypeCode` / 整型参数查询仍返回旧占位 `0` / `null`，不可据此判定类型存在性。

[独立选项测试](../../Assets/Tests/Config/GasChoiceTests.cs) 上轮通过 3/3；本轮改写别名用例并补齐两种关闭顺序、同逻辑不同参数冲突，本轮 6/6 通过。默认 JSON 支持[四类扁平输入](../guides/G003-gas-quickstart.md#默认-json-单条格式)。[T025](../tests/T025-p004-binding-cue-bridge.md) 中 ConfigLoader 9/9，含运行时 Cue 创建与 MMC 计算、单文件与目录重载两例（坏数据保留旧配置，有效条目替换）。补齐测试宿主属性集注册后 ConfigWorkflow 4/4。

<a id="gas-config-onboarding"></a>

## GAS 缺少自有空表与官方 Config 接入

**范围：** 当前未发布工作区中新项目的 GAS 表格接入。已有 [Demo 表工程](../../Assets/Demo/Table/luban.conf) 和 [旧 Editor 导出入口](../../Assets/NexusFramework.GAS/Editor/GASSettingAsset.cs)，但它们依赖现成项目表和旧脚本；[R003](../requirements/R003-luban-config-loader-helper-methods.md)／[R004](../requirements/R004-runtime-asc-creation-from-luban.md) 也尚缺真实表到玩法的完整证据。[官方首切](../tests/gas-config-onboarding-official.md) 已能从空目录创建 ASC 与属性表并经 NF.Config 启动角色，其他表不据此结项。

**期望交付：** GAS 自己维护不含 Demo 数据的空表、表头和类型；Unity Editor 提供创建、校验和生成入口。创建仅补缺失文件，不覆盖现有表，且创建空表不依赖 Python；校验和生成复用 [Config 工具](../../Tools/ConfigDataPacks/config_data_packs.py)，不再新增加载链。正式表由 NF.Config 注册和合并，GAS 提供官方映射，将合并结果装配为属性集、ASC 等战斗定义；保留纯 C# 注册路径。首个可验收表集、GAS 程序集依赖方式以及旧加载链的兼容期仍待确定；剩余 Tag、技能、效果、时间轴、Cue 和 MMC 不能因首例通过就记为完成。

**后续实测：** [独立宿主](../tests/gas-config-onboarding-official.md) 已验证 11 表。`Logs/is004-first.xml` 两个授予用例均未扣费，生产激活条件误读旧标签缓冲；`STryActivateAbility` 改为按当前 World 调用 `BattleTags.EvaluateRequirement`。`Logs/is004-movement.xml` 中官方夹具 10/10，含基础包和覆盖包 Mana 64→53/48、Cue 一次，废除初始 Tag 后 Mana 仍为 64、Cue 零次。范围为单轨时间轴、自身瞬时增减、线性 MMC 和已注册无参 Cue，并非全类型序列化。

**验收边界：** 空表工程能生成；填入真实属性和 ASC 后能创建并发布角色，按包覆盖能改变实际读到的属性，缺关键引用时有定位诊断。仅生成文件或得到 Carrier ID 不算通过。暂可沿用 [编程式配置](../guides/G003-gas-quickstart.md#接入自己的工程) 或 [现有 Luban 桥接](../guides/G004-luban-workflow.md#生成-unity-桥接)；旧工具的具体问题仍归 [IS003](IS003-luban.md)，不重复登记。

## 附加施加条件与免疫 Cue

[WorldService](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/Services/WorldService.cs#L92) 注册了所需标签与免疫检查，没有注册仍为占位的附加应用条件系统。免疫可以阻挡效果，但[免疫 Cue 分支](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/ECS/System/GameplayEffect/Operation/CheckApply/SCheckImmunityTags.cs#L42)仍是 TODO。本段描述发布版；工作区的 Tag 条件另见下节。

工作区 `ConfApplicationCondition` 要求目标满足所有附加标签，空条件不拦截。移除 `WithAny` 预筛后，[T025](../tests/T025-p004-binding-cue-bridge.md) 生产 GAS 53/53 中包含标签组合 3、空条件 2、共享冷却 1。专用免疫 Cue 未据此结项。

## 工作区普通 Cue 播放条件仍用旧 Tag 缓冲

在未发布基线 `a2cbd4e` 上，[`CueHelper.TryPlayCueOnAsc`](../../Assets/NexusFramework.ECS/Battle/Execution/Cue/CueHelper.cs#L200) 只读 `BFixedTag`，导致生产宿主的子 Tag 无法满足父级播放条件。工作区修复已改读当前 World 的生产 `BattleTags`，旧宿主仍按固定 Tag 精确匹配。[专项验收](../tests/gas-cue-tag-conditions.md)覆盖父级命中、禁止 Tag 拦截与旧宿主对照；修复已通过 [T024](../tests/T024-p004-integration.md)，不包括专用免疫 Cue 或持续 Cue 完整生命周期。

<a id="snapshot-dispel"></a>

## 工作区快照的按 Tag 驱散失效

适用 **未发布工作区的生产快照宿主**。在 [G007 堆叠配方](../guides/G007-gas-recipes.md#effect-recipes)的效果 `22` 添加两次、确认角色的 `example.state.marked` 存在。注册效果 `23`，仅包含 `new ConfRemoveEffectWithTags { all = new[] { 42 } }`，再对同一目标施加并推进逻辑步、发布快照。预期效果 `22` 提前移除，目标无其他来源时状态 Tag 消失；实际推进三步后仍存在。见 [T008](../tests/T008-developer-guides.md)。

修复前，[驱散系统](../../Assets/NexusFramework.ECS/Battle/Execution/System/GameplayEffect/Operation/Apply/SRemoveEffectWithTags.cs) 经旧的 `SingletonGameplayTagMap` 比较效果 Tag，而生产装配把实际映射放在 `BattleTags`。现在驱散使用当前 World 的映射，并在瞬时效果结算前执行。多效果驱散按实例移除缓冲项，不误删相邻效果。见 [I006](../implementations/I006-gas-effect-dispel-tags.md) 与 [T009](../tests/T009-gas-effect-dispel-tags.md)。框架仍没有公开的按效果实例撤销请求。

<a id="snapshot-effect-tag-conditions"></a>

## 工作区效果施加、免疫与持续条件仍用旧 Tag 查询

`ConfApplicationRequiredTags`、`ConfEffectImmunityTags` 和 `ConfOngoingRequiredTags` 曾使用旧 map 和 ASC 缓冲，而非生产 `BattleTags`。未发布工作区已迁移三个条件的生产查询；未安装生产 Tag 上下文的旧宿主保留原路径。各条件的正反例和旧宿主回归见 [专项对照](../tests/gas-effect-tag-conditions-baseline.md)，合入验证见 [T023](../tests/T023-is004-gas-config-integration.md)。不将按 Tag 驱散、Ability 冷却或 Tag 授予的证据替代本条验收。
