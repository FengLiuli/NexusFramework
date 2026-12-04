# G003 GAS 接入：从 ASC 到能力和效果

## 内容清单

最后编辑版本：2.1.0

适用性：GAS `2.1.0` 与 Core `2.1.0`。从 2.0.0 升级请查看 [GAS 接入变化](../implementations/I002-core-service-composition.md#gas-与-demo-接入)。Play Mode 实际记录见 [T005](../tests/T005-project-verification.md#d015-验证记录)。

| 内容 | 状态 | 依据 |
|---|---|---|
| 仓库 Demo | 正在进行 | 工作区已运行 Play Mode；数值与日志差异见 [IS002](../issues/IS002-gas.md#demo-技能参数与输出不一致)。 |
| 宿主接入 | 正在进行 | 有历史 EditMode 分项证据；未执行宿主主流程。 |

## 在仓库打开 Demo

1. 用 [ProjectVersion.txt](../../ProjectSettings/ProjectVersion.txt) 声明的编辑器打开整个仓库，等待依赖解析和脚本编译。
2. 打开 [EmberheartDemo](../../Assets/Demo/Scenes/EmberheartDemo.unity) 并进入 Play Mode。示例的[场景驱动](../../Assets/Demo/Scripts/DemoSceneManager.cs)创建玩家/敌人，为 ASC 添加属性并授予技能；[Demo 架构](../../Assets/Demo/Architecture/DemoGameArchitecture.cs)编程式注册配置，不要求先重新生成表。
3. 选中 Game 视图，按 `Q` / `W` / `E` / `R` 提交演示技能请求，或按 `F1` 查看调试输出。以按键请求日志或 `F1` 主动读取为观察依据，不依赖当前 [Demo 事件订阅](../issues/IS002-gas.md#事件订阅与转发不一致)。能否激活取决于能力自己的判定，单次按键不保证命中或成功。

## 接入自己的工程

1. 按[安装指南](G001-install-and-release.md#install)同时安装 Core 和 GAS。Demo 场景不随 UPM 子包分发，可在本仓库对照 `DemoGameArchitecture` 和 `DemoSceneManager`。
2. 继承 `GASArchitecture`，包内组件在架构 `OnInit()` 前初始化；如需追加组件，在 `RegisterComponents()` 调用基类后注册。在 `OnInit()` 向 `ConfigModel` 注册所需的 Tag 层级、属性集和 ASC 配置，以及 Ability、Effect、Cue 等用到的配置。初始化前准备要注册的数据；不要假设默认 JSON 加载器会填满配置。用表格时按 [Luban 指南](G004-luban-workflow.md)接入。
3. 对实例调用 `Initialize()`，再用 `CreateGASCarrier("example:hero", ascId, gameObject)` 创建 ASC；无需对象绑定时可省略 `gameObject`。检查配置 ID 已存在：缺失会得到没有预设属性和能力的骨架，而不是初始化异常。
4. 用 `AbilityService.TryActivate(carrier, abilityCode)` 提交激活，或用 `EffectService.ApplyEffect(effectId, target, source)` 提交效果。待 FixedStep 推进再读 `IsActive`、属性值或事件；`TryActivate` 返回 `true` 只说明已提交。使用 `GetService<ITagService>()` 访问已配置的字符串 Tag。
5. `DestroyGASCarrier` 负责解绑和销毁 ASC 本体，不会级联清理独立 Ability、Effect 实体。仅在宿主已停止相关请求，并确认这些附属实体已拆除或完成其生命周期后销毁 ASC；不要在激活请求仍排队时直接销毁角色。GameObject 由宿主自行清理；架构退出时调用 `Dispose`。

可对照[能力流程测试](../../Assets/Tests/ECS/AbilityPipelineTests.cs)和[效果流程测试](../../Assets/Tests/ECS/EffectPipelineTests.cs)：它们从已注册的测试配置发起请求，推进 ECS，再验证状态，不依赖等待固定数量的画面帧。[运行时设计](../designs/D011-gas-runtime.md)列出暂不支持的默认 JSON 和 Cue 查询路径。
