# NexusFramework GAS

**3.0.0-pre.1** · [Git 安装依赖](https://github.com/FengLiuli/NexusFramework/blob/gas-v3.0.0-pre.1/Release/upm/gas.json) · [Atlas 用法知识](Documentation~/index.md)

## 整合分支的接入变化

以下用法适用于 Core、GAS 3.0.0-pre.1 和 ECS 0.3.0-pre.1。

### 必须从表创建角色时

Emberheart 示例在创建角色前调用 `RequiredBattleTables.RegisterRequiredActor`。它检查表已经装载、指定角色行存在、直接引用的属性集和技能可用，并核对技能消耗效果。失败时终止本次启动。零号角色有自己的配置，缺行时不能静默变为默认一级角色。

纯代码宿主无需提供这些表。旧生成桥对未装载的表可返回空诊断或跳过登记，所以还要核对实际行及最终创建回执。项目代码在 `Assets/Demo/Emberheart/GAS`，独装 GAS 无需引用 Demo 或安装 Luban。

战斗执行适配层已移到 `NexusFramework.GAS/Battle`。使用 `NexusFramework.GAS.ECS` 中的配置、任务、事件或执行类型时，在调用者的 asmdef 中引用 `NexusFramework.GAS.Execution`。业务宿主仍使用 `NexusFramework.GAS`。只有执行适配层直接调用 Entities。单独安装 ECS 不再提供战斗类型。

### 从类型图鉴建立玩法实例

通过 UPM 安装时，`GameplayCatalog` 从 Config `0.2.0-pre.1` 起启用。仓库内直接编译 Assets 时使用配套源码。旧版 Config 和仍标为 `0.1.0-pre.1` 的本地 UPM 包只启用原有表桥。需要预设时请使用 All 预览工具生成的 `gas-config.json` 或 `all.json`。不装 Config 时可自行实现 `IGameplayPresetCatalog`。

1. 在宿主初始化后向 `ICarrierService` 注册项目对象类型。以 `RegisterGameplayTrait<T>` 绑定普通 DataTrait 的字段、旧配方所用组码和字段码、上下界及读取函数。每个字段只在 Carrier 数值槽保留一份可写基础值。读取获得的 Trait 是当前投影，改它不会写回。
2. 项目实现 `IGameplayPresetCatalog`，以对象类型和行键共同查询。返回的 `GameplayPreset` 可包含标签、技能码和 `With<T>` 指定的完整初值。组码只用于旧配方寻址。新对象无需再注册 ASC、AttributeSet 或编写 Controller。
3. 选装 Config 时，额外引用 `NexusFramework.Config` 和 `NexusFramework.GAS.Config`。在独立的配置宿主里由 `PresetBuilder.Map` 或 `Set` 构建 `PresetCatalog`。用 `NexusFramework.GAS.ConfigOnboarding.GameplayCatalog.Map<T>` 将各对象类型绑定到表和转换函数。不同表可以有相同行键。旧配置可先保留 ASC 路径，逐类迁移并对照发布值。需要等级的项目请显式保留旧入口或映射等级 Trait。
4. 在可提交阶段调用 `RequestCreateFromPreset(catalog, type, row)`。已有实例调用 `RequestAttachFromPreset(catalog, id, row)`，查表使用该实例自己的类型，已有 Trait 的基础值和身份保留。无映射或字段不完整时按拒绝处理。等待 EndFrame 和下一次成功的 TryBeginFrame 后，检查回执的每个结果及读取值。

普通数值修改和有效的持续效果在同一个结算过程中合并。持续效果不覆盖基础值，撤销或到期后保留期间的永久升级。效果定义可供多次施加，运行中的持续期、层数和周期由执行层维护，无须额外创建 Carrier。技能费用和直接施加效果都可以使用这条路径。Cue 处理器的成功与否不能决定命中或费用。

采矿样例及战斗对照见 `Assets/Tests/Runtime/ProductionGASRegressionTests.GameplayPresets.cs`。可选配置桥的两表同名行样例见 `Assets/Tests/GasConfigOnboarding/GasConfigOnboardingTests.cs`。

### 对同一技能的多份授予分别操作

用 `host.RequestGrantAbility(actor, code, out var grant)` 申请一份技能。保留本次返回的 `AbilityGrant`，检查受理状态和下一次开帧时的回执。授予成功后可用以下调用分别操作它。

| 操作 | 调用 |
| --- | --- |
| 激活 | `host.RequestActivateAbility(grant)` |
| 提前取消 | `host.RequestCancelAbility(grant)` |
| 结束 | `host.RequestEndAbility(grant)` |
| 撤销这一份 | `host.RequestRemoveAbility(grant)` |

授予身份只在本宿主、本次授予期间有效。来源撤销时清除对应身份。恢复存档时从来源重建授予。按角色和技能码调用只接受唯一匹配，多份同码时回执为 `ValidationFailed`。确实要撤下全部同码技能时显式调用 `RequestRemoveAllAbilities(actor, code)`。

时间轴提前取消会释放任务。无参重播从授予时绑定的配置重新构建失效任务，显式参数仍需通过原绑定的校验。即时费用中针对同一字段的多个加减项按顺序试算，真正的扣费仍在费用任务到达时执行。激活请求回执成功只表示命令执行过，实际激活和费用分别通过事件与发布值确认。

在仓库根目录运行 `python Tools/verify-gas-contracts.py --unity <Unity.exe>` 启动隔离的本地包测试。增加 `--ecs-only` 可核对只含 Core 和 ECS 的宿主。每批在 `TestResults/GasContracts` 下保留依赖锁、XML、日志及进程状态。

最后编辑版本：3.0.0-pre.1

战斗执行程序集随 GAS 分发，直接使用战斗类型时请引用 `NexusFramework.GAS.Execution`。

`com.nexusframework.gas` —— 基于 NexusFramework Core 与 Unity DOTS/ECS 的 Gameplay Ability System，提供属性（Attribute）、效果（GameplayEffect）、能力（Ability）、Tag、Cue 与 MMC 的完整管线。

## 安装

要求 Unity 2022.3.0f1 或更高版本。UPM 只支持精确版本，不支持 `^`、`~` 或范围表达式。

将 Core、ECS 和 GAS 三项合并到宿主 `Packages/manifest.json`，不要替换其他依赖。

```json
{
  "dependencies": {
    "com.nexusframework.core": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework#core-v3.0.0-pre.1",
    "com.nexusframework.ecs": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework.ECS#ecs-v0.3.0-pre.1",
    "com.nexusframework.gas": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework.GAS#gas-v3.0.0-pre.1"
  }
}
```

## 当前接入

`GASArchitecture` 负责配置、服务和表现装配，`BattleRuntime` 在同一个 ECS Carrier 根执行。角色不是另一个独立 ASC ID：用创建回执取得 Carrier ID，后续请求和快照查询都使用这个 ID。

战斗帧由宿主推进。使用 `BattleRuntime` 时，运行时按累计时间执行逻辑步并更新表现。不要再对同一个 World 调用 `Update()`，也不要依赖它提供标准固定步组或帧首命令缓冲。需要由 Unity 循环推进的独立 World 可调用 `BattleSystemSchedule.Install`，该入口在固定步前回放 `BeginSimulationEntityCommandBufferSystem`。其中 `forwardEvents` 只控制事件转发。

1. 子类 `OnInit()` 中调用 `base.OnInit()`，在 `GetModel<ConfigModel>()` 登记标签、属性、ASC、技能与效果。`base.OnInitialized()` 安装启动目录；不要在启动后覆盖 `RegisterTagHierarchy` 或 `RegisterAttrSetDef`。
2. 初始化宿主并用 `GetService<ICarrierService>().RegisterType("example:hero")` 注册角色类型。每次 `TryBeginFrame()` 成功后读取已发布状态、提交请求，最后用 `EndFrame(elapsedSeconds)` 封口。下一次成功开帧才发布快照、完成回执和派发事件。
3. `RequestCreateGASCarrier(typeKey, ascId, gameObject)` 需分别检查创建和启用两项结果；对已存在的根用 `RequestEnableGASCarrier`。`Rejected` 表示未排队；`Queued` 不是玩法成功。激活用 `RequestActivateAbility`，再观察 `GASAbilityActivatedEvent`、`TryGetAttribute` 或标签。`RequestDestroyGASCarrier` 清理角色，宿主退出时 `Dispose()`。

### 类型配对与配置来源

在宿主的 `OnInit()` 中，逻辑键和参数在本地目录一次登记。以下片段注册一个使用内置日志逻辑的别名，并将单条 JSON 定义交给模型：

```csharp
// 需要 NexusFramework.GAS.Config、NexusFramework.GAS.Models 和 NexusFramework.GAS.ECS。
BattleTypes.Abilities.Register("example.ability.log", typeof(ALDebugLog), typeof(XParamString));
var loader = new JsonConfigLoader(BattleTypes);
var ability = loader.ParseAbility(@"{""Code"":11,""Type"":""example.ability.log"",""Value"":""ready""}");
if (ability == null) throw new System.InvalidOperationException("Invalid ability definition.");
GetModel<ConfigModel>().RegisterAbility(11, ability);
```

- `BattleTypes` 与 `GetService<CueService>().Types` 是同一份目录。`Abilities`、`Tasks`、`Mmcs`、`Catchers` 与 `Cues` 分开登记。默认 JSON 加载器和 `new LubanConfigLoader(BattleTypes)` 只查指定目录。无参加载器供使用静态注册的旧工具，不是生产回退机制。
- C# 直接传组件；JSON 支持有限的单行组合；Luban 需运行表生成和 `NF.GAS > Generate > LubanConfigLoader`；可选的 NF.Config 在包合并后调用 `GasTableConfiguration.ReadCombat`，再在 `OnInit()` 中 `snapshot.InstallDuringInitialization(this)`。模型与 ECS 共用战斗定义预检，不替代数据包的引用诊断。
- 已配置的 ASC `0` 按表创建，未配置的 `0` 才是一级空角色。未知非零 ASC 或缺失引用会拒绝请求。纯数据技能可以没有 `MCConfAbilityLogic`；声明逻辑就必须提供合法实现、构造和参数。JSON `ActivationBlockedTags` 命中任一项即阻止激活。
- 生产模型复制配置和参数，运行期显式覆盖只影响后续请求；已授予的内建时间轴保留其原效果和任务。提交的激活参数也独立复制。传入的 Unity 资源和 GameObject 仍由项目管理。

## 文档与链接

[当前源码接入与完整 HP 示例](https://github.com/FengLiuli/NexusFramework/blob/main/docs/guides/G003-gas-quickstart.md) · [加固验证与已知限制](https://github.com/FengLiuli/NexusFramework/blob/main/docs/tests/gas-release-verification.md)。下列固定版本链接供已发布包查阅。

- [CHANGELOG.md](./CHANGELOG.md)
- [GAS 运行时设计](https://github.com/FengLiuli/NexusFramework/blob/core-v2.2.0/docs/designs/D011-gas-runtime.md)
- [GAS 接入指南](https://github.com/FengLiuli/NexusFramework/blob/core-v2.2.0/docs/guides/G003-gas-quickstart.md)
- [Luban 配置指南](https://github.com/FengLiuli/NexusFramework/blob/core-v2.2.0/docs/guides/G004-luban-workflow.md)
- [UPM 包与发布设计](https://github.com/FengLiuli/NexusFramework/blob/core-v2.2.0/docs/designs/D013-package-release.md)

## 过渡 API

<!-- BEGIN TRANSITIONAL APIS（由扫描器生成，勿手改） -->

## Transitional APIs

| Deprecated API | Replacement | Since | Remove in |
|---|---|---|---|

<!-- END TRANSITIONAL APIS -->

## 与 Core 的兼容关系

| 本包版本 | 依赖 Core（最低） | 已验证 Core 范围 | Unity 最低 | 备注 |
|---|---|---|---|---|
| `3.0.0-pre.1` | `3.0.0-pre.1` | 配套 ECS `0.3.0-pre.1` | 2022.3 | 宿主类型目录与严格配置 |
| `2.2.0` | `2.2.0` | 配套 ECS `0.2.0-pre.1` | 2022.3 | 已发布基线，使用宿主帧与 Carrier 请求 |
| `2.1.0` | `2.1.0` | 仓库回归通过；Git 宿主待复验 | 2022.3.62f2c1 | 破坏性装配 API 变更 |
| `2.0.0` | `2.0.0` | 待验证 | 2022.3 | 首个正式版本 |
