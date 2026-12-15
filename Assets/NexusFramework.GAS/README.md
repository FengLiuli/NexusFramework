# NexusFramework GAS

最后编辑版本：2.2.1（候选）

当前源码为 GAS `2.2.1` 候选，精确依赖 Core `2.2.0` 和 ECS `0.2.0-pre.2`。拟发布标签为 `gas-v2.2.1` 与 `ecs-v0.2.0-pre.2`，目前均不可用于安装。下方 Git URL 只安装 **2.2.0 发布基线**，不包含本页后半部分的宿主目录与严格校验；试用补丁请从同一源码树使用配套 GAS/ECS。

`com.nexusframework.gas` —— 基于 NexusFramework Core 与 Unity DOTS/ECS 的 Gameplay Ability System，提供属性（Attribute）、效果（GameplayEffect）、能力（Ability）、Tag、Cue 与 MMC 的完整管线。

## 安装

要求 Unity 2022.3.0f1 或更高版本。UPM 只支持精确版本，不支持 `^`、`~` 或范围表达式。

将 Core、ECS 和 GAS 三项合并到宿主 `Packages/manifest.json`，不要替换其他依赖。

```json
{
  "dependencies": {
    "com.nexusframework.core": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework#core-v2.2.0",
    "com.nexusframework.ecs": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework.ECS#ecs-v0.2.0-pre.1",
    "com.nexusframework.gas": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework.GAS#gas-v2.2.0"
  }
}
```

## 当前接入

`GASArchitecture` 负责配置、服务和表现装配，`BattleRuntime` 在同一个 ECS Carrier 根执行。角色不是另一个独立 ASC ID：用创建回执取得 Carrier ID，后续请求和快照查询都使用这个 ID。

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
| `2.2.1` 候选 | `2.2.0` | 配套 ECS `0.2.0-pre.2` | 2022.3 | 宿主类型目录与严格配置校验；尚未发布 |
| `2.2.0` | `2.2.0` | 配套 ECS `0.2.0-pre.1` | 2022.3 | 已发布基线，使用宿主帧与 Carrier 请求 |
| `2.1.0` | `2.1.0` | 仓库回归通过；Git 宿主待复验 | 2022.3.62f2c1 | 破坏性装配 API 变更 |
| `2.0.0` | `2.0.0` | 待验证 | 2022.3 | 首个正式版本 |
