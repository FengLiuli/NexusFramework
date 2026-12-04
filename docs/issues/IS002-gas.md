# IS002 GAS 与 Demo 已知问题

## 内容清单

最后编辑版本：2.1.0

| 内容 | 状态 | 依据 |
|---|---|---|
| [计时器初始化依赖 World 就绪](#计时器初始化依赖-world-就绪) | 未开始 | 静态核对 `TimerService` 和 `WorldService`；R012 暂不修复，未运行逆序启动测试。 |
| [销毁 ASC 不级联](#销毁-asc-不级联) | 未开始 | `43649f9`，源码确认清理范围，整角色销毁未复测。 |
| [Demo 与属性绑定订阅类型不一致](#事件订阅与转发不一致) | 未开始 | `43649f9`，静态对照订阅和转发类型。 |
| [Demo 技能参数与输出不一致](#demo-技能参数与输出不一致) | 未开始 | 2.1.0 工作区：Play Mode 观察；未定位数值差异根因。 |
| [默认配置和编辑辅助占位](#默认配置与编辑辅助) | 未开始 | `43649f9`，已核对对应返回值或 TODO。 |
| [效果附加条件与免疫 Cue](#附加施加条件与免疫-cue) | 未开始 | `43649f9`，已核对系统注册；是否交付增强能力未排期。 |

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

[EmberheartDemo](../../Assets/Demo/Scenes/EmberheartDemo.unity) 在本轮 Play Mode 中成功创建角色、发出技能 `1001` 请求并进入火球逻辑。授予四个演示技能时，[MCConfAbilityLogic](../../Assets/NexusFramework.GAS/ECS/Ability/Component/Static/MCAbilityLogic.cs#L39) 报参数为空；随后 `F1` 读到主角 HP 450、MP 200，敌人 HP 500，与[火球日志](../../Assets/Demo/Architecture/DemoAbilities.cs#L64)描述的伤害和法力消耗不一致。两种现象是否同因尚未定位，不以日志文字代替实际战斗数值。执行记录见 [T005 的 D015 验证记录](../tests/T005-project-verification.md#d015-验证记录)。

## 默认配置与编辑辅助

默认 [JsonConfigLoader](../../Assets/NexusFramework.GAS/Config/JsonConfigLoader.cs) 只提供部分能力，不能通用导入 Ability、Effect、Cue 或 MMC。可用 [GAS 接入指南](../guides/G003-gas-quickstart.md) 的编程式配置，或按 [Luban 指南](../guides/G004-luban-workflow.md) 使用生成的桥接。另有 [CueHelper](../../Assets/NexusFramework.GAS/ECS/Cue/CueHelper.cs) 类型 Code/参数查找占位、[GeneralGasChoiceHelper.AttrSets](../../Assets/NexusFramework.GAS/Config/GeneralGasChoiceHelper.cs#L31) 返回空列表，不能将这些返回值当作配置不存在的依据。

## 附加施加条件与免疫 Cue

[WorldService](../../Assets/NexusFramework.GAS/Services/WorldService.cs#L92) 注册了所需标签与免疫检查，没有注册仍为占位的附加应用条件系统。免疫可以阻挡效果，但[免疫 Cue 分支](../../Assets/NexusFramework.GAS/ECS/System/GameplayEffect/Operation/CheckApply/SCheckImmunityTags.cs#L42) 仍是 TODO。业务不要依赖这两条未落地能力。
