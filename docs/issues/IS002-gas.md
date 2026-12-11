# IS002 GAS 与 Demo 已知问题

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [计时器初始化依赖 World 就绪](#计时器初始化依赖-world-就绪) | 未开始 | 静态核对 `TimerService` 和 `WorldService`；R012 暂不修复，未运行逆序启动测试。 |
| [销毁 ASC 不级联](#销毁-asc-不级联) | 未开始 | `43649f9`，源码确认清理范围，整角色销毁未复测。 |
| [Demo 与属性绑定订阅类型不一致](#事件订阅与转发不一致) | 未开始 | `43649f9`，静态对照订阅和转发类型。 |
| [Demo 技能参数与输出不一致](#demo-技能参数与输出不一致) | 未开始 | 2.1.0 已观察；P002 未发布工作区再次复现，根因未定位。 |
| [默认配置和编辑辅助占位](#默认配置与编辑辅助) | 未开始 | `43649f9`，已核对对应返回值或 TODO。 |
| [GAS 缺少自有空表与官方 Config 接入](#gas-config-onboarding) | 未开始 | 未发布工作区：已有 Demo 专用表和旧导出菜单，尚无从空工程创建 GAS 空表并由 NF.Config 统一注册的官方入口。 |
| [效果附加条件与免疫 Cue](#附加施加条件与免疫-cue) | 未开始 | `43649f9`，已核对系统注册；是否交付增强能力未排期。 |
| [工作区快照的按 Tag 驱散失效](#snapshot-dispel) | 已完成 | 未发布工作区：[I006 修复](../implementations/I006-gas-effect-dispel-tags.md) · [T009 复测](../tests/T009-gas-effect-dispel-tags.md)。 |
| [工作区效果施加、免疫与持续条件仍用旧 Tag 查询](#snapshot-effect-tag-conditions) | 未开始 | 源码已定位；不随驱散修复关闭。 |

## 范围

- NF.GAS → Carrier、Tag 与桥接 → GASArchitecture
- NF.GAS → Cue 与事件 → EventBridgeService、GASAttributeBindable
- NF.GAS → 配置与代码生成 → JsonConfigLoader、GeneralGasChoiceHelper
- NF.GAS → Effect、Attribute 与 MMC → WorldService

## 计时器初始化依赖 World 就绪

[TimerService.OnInit](../../Assets/NexusFramework.GAS/Services/TimerService.cs#L11) 直接用 `WorldService.EntityManager` 建立计时器单例，而该属性由 [WorldService.OnInit](../../Assets/NexusFramework.GAS/Services/WorldService.cs#L15) 设置。若计时器先初始化，即使两个服务都已注册，也可能启动失败。[R012](../requirements/R012-core-service-composition.md#gas-装配适配) 保留 GAS 现有的 [World → Timer 注册顺序](../../Assets/NexusFramework.GAS/GASArchitecture.cs#L33) 作为暂行措施，不把注册顺序视为 Core 的初始化保证。本项暂不修复，未运行逆序启动测试。

## 销毁 ASC 不级联

预期整角色移除后不再有指向旧 ASC 的活动请求。[DestroyGASCarrier](../../Assets/NexusFramework.GAS/GASArchitecture.cs#L152) 只清理映射、ASC 自身属性数组和 ASC/Carrier；独立的 Ability/Effect 实体没有在此路径剥离。[激活系统](../../Assets/NexusFramework.GAS/ECS/System/Ability/STryActivateAbility.cs#L90) 随后仍可能访问旧 Owner。宿主应先停发请求并确认附属实体已清理，不把调用该方法或编辑器分项测试当作整角色回收保证。

## 事件订阅与转发不一致

[DemoSceneManager](../../Assets/Demo/Scripts/DemoSceneManager.cs#L175) 和 [GASAttributeBindable](../../Assets/NexusFramework.GAS/Binding/GASAttributeBindable.cs#L25) 订阅带 `GAS` 前缀的托管类型；[EventBridgeService](../../Assets/NexusFramework.GAS/Services/EventBridgeService.cs#L18) 转发另一组 ECS 事件。没有找到这些事件之间的转换发布路径。对照 Demo 时使用按键请求日志或 `F1` 主动读取，不将缺少桥接日志误判为能力未执行。

## Demo 技能参数与输出不一致

[EmberheartDemo](../../Assets/Demo/Scenes/EmberheartDemo.unity) 在本轮 Play Mode 中成功创建角色、发出技能 `1001` 请求并进入火球逻辑。授予四个演示技能时，[MCConfAbilityLogic](../../Assets/NexusFramework.GAS/ECS/Ability/Component/Static/MCAbilityLogic.cs#L39) 报参数为空；随后 `F1` 读到主角 HP 450、MP 200，敌人 HP 500，与[火球日志](../../Assets/Demo/Architecture/DemoAbilities.cs#L64)描述的伤害和法力消耗不一致。两种现象是否同因尚未定位，不以日志文字代替实际战斗数值。2.1.0 的执行记录见 [T005](../tests/T005-project-verification.md#d015-验证记录)；P002 未发布工作区复现相同现象，施法前后对照见 [T006](../tests/T006-core-service-composition-fix.md#m4-verification)。

## 默认配置与编辑辅助

默认 [JsonConfigLoader](../../Assets/NexusFramework.GAS/Config/JsonConfigLoader.cs) 只提供部分能力，不能通用导入 Ability、Effect、Cue 或 MMC。可用 [GAS 接入指南](../guides/G003-gas-quickstart.md) 的编程式配置，或按 [Luban 指南](../guides/G004-luban-workflow.md) 使用生成的桥接。另有 [CueHelper](../../Assets/NexusFramework.GAS/ECS/Cue/CueHelper.cs) 类型 Code/参数查找占位、[GeneralGasChoiceHelper.AttrSets](../../Assets/NexusFramework.GAS/Config/GeneralGasChoiceHelper.cs#L31) 返回空列表，不能将这些返回值当作配置不存在的依据。

<a id="gas-config-onboarding"></a>

## GAS 缺少自有空表与官方 Config 接入

**范围：** 当前未发布工作区中新项目的 GAS 表格接入。已有 [Demo 表工程](../../Assets/Demo/Table/luban.conf) 和 [旧 Editor 导出入口](../../Assets/NexusFramework.GAS/Editor/GASSettingAsset.cs)，但它们依赖现成项目表和旧脚本；[R003](../requirements/R003-luban-config-loader-helper-methods.md)／[R004](../requirements/R004-runtime-asc-creation-from-luban.md) 也尚缺真实表到玩法的完整证据。现在从一个空业务目录开始，仍不能直接用官方入口创建 GAS 样板空表、生成配置并通过 NF.Config 启动角色。

**期望交付：** GAS 自己维护不含 Demo 数据的空表、表头和类型；Unity Editor 提供创建、校验和生成入口。创建仅补缺失文件，不覆盖现有表，且创建空表不依赖 Python；校验和生成复用 [Config 工具](../../Tools/ConfigDataPacks/config_data_packs.py)，不再新增加载链。正式表由 NF.Config 注册和合并，GAS 提供官方映射，将合并结果装配为属性集、ASC 等战斗定义；保留纯 C# 注册路径。首个可验收表集、GAS 程序集依赖方式以及旧加载链的兼容期仍待确定；剩余 Tag、技能、效果、时间轴、Cue 和 MMC 不能因首例通过就记为完成。

**验收边界：** 空表工程能生成；填入真实属性和 ASC 后能创建并发布角色，按包覆盖能改变实际读到的属性，缺关键引用时有定位诊断。仅生成文件或得到 Carrier ID 不算通过。暂可沿用 [编程式配置](../guides/G003-gas-quickstart.md#接入自己的工程) 或 [现有 Luban 桥接](../guides/G004-luban-workflow.md#生成-unity-桥接)；旧工具的具体问题仍归 [IS003](IS003-luban.md)，不重复登记。

## 附加施加条件与免疫 Cue

[WorldService](../../Assets/NexusFramework.GAS/Services/WorldService.cs#L92) 注册了所需标签与免疫检查，没有注册仍为占位的附加应用条件系统。免疫可以阻挡效果，但[免疫 Cue 分支](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/Assets/NexusFramework.GAS/ECS/System/GameplayEffect/Operation/CheckApply/SCheckImmunityTags.cs#L42)仍是 TODO。本段描述发布版；工作区的 Tag 条件另见下节。

<a id="snapshot-dispel"></a>

## 工作区快照的按 Tag 驱散失效

适用 **未发布工作区的生产快照宿主**。在 [G007 堆叠配方](../guides/G007-gas-recipes.md#effect-recipes)的效果 `22` 添加两次、确认角色的 `example.state.marked` 存在。注册效果 `23`，仅包含 `new ConfRemoveEffectWithTags { all = new[] { 42 } }`，再对同一目标施加并推进逻辑步、发布快照。预期效果 `22` 提前移除，目标无其他来源时状态 Tag 消失；实际推进三步后仍存在。见 [T008](../tests/T008-developer-guides.md)。

修复前，[驱散系统](../../Assets/NexusFramework.ECS/Battle/Execution/System/GameplayEffect/Operation/Apply/SRemoveEffectWithTags.cs) 经旧的 `SingletonGameplayTagMap` 比较效果 Tag，而生产装配把实际映射放在 `BattleTags`。现在驱散使用当前 World 的映射，并在瞬时效果结算前执行。多效果驱散按实例移除缓冲项，不误删相邻效果。见 [I006](../implementations/I006-gas-effect-dispel-tags.md) 与 [T009](../tests/T009-gas-effect-dispel-tags.md)。框架仍没有公开的按效果实例撤销请求。

<a id="snapshot-effect-tag-conditions"></a>

## 工作区效果施加、免疫与持续条件仍用旧 Tag 查询

`ConfApplicationRequiredTags`、`ConfEffectImmunityTags` 和 `ConfOngoingRequiredTags` 的执行路径仍使用旧 map 和 ASC 缓冲，而不是生产 `BattleTags`。这三个条件不属于本次驱散修复；上线前应为所用条件跑正反例，不能以驱散、Ability 冷却或 Tag 授予的测试证明其可用。
