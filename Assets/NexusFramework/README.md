# NexusFramework Core

**3.0.0-pre.2** · [Git 安装依赖](https://github.com/FengLiuli/NexusFramework/blob/core-v3.0.0-pre.2/Release/ai-v0.1.0-pre.1/upm/core.json) · [用法与知识](Documentation~/index.md) · [变更记录](CHANGELOG.md)

本版更新随包知识、说明和版本信息。运行时代码与 `3.0.0-pre.1` 相同。单独使用 Core 无需安装 ECS 或 AI。

**从旧版升级时请核对 API 迁移说明。** 参见 [All 3.0 迁移](https://github.com/FengLiuli/NexusFramework/blob/all-v3.0.0-pre.1/Assets/NexusFramework.All/README.md#从旧版升级)。

**从 2.0.0 升级需迁移公共 API。** 参见 [2.1.0 变更日志](./CHANGELOG.md)及[迁移表](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/docs/implementations/I002-core-service-composition.md#api-迁移与-core-示例)。

`com.nexusframework.core` —— 模块化 MVCS + CQRS 游戏框架核心，提供架构生命周期、服务/模型容器、事件、数据载体（Carrier / Trait）、Tag 与 Identity 子系统。

## 安装

面向 Unity 2022.3。先保存工程的 `Packages/manifest.json` 和 `Packages/packages-lock.json`。使用已发布标签时，把下面一项并入现有 `dependencies`。在源码目录可运行 `python -I Tools/generate-upm-manifest.py core` 获取本地片段。

```json
{
  "dependencies": {
    "com.nexusframework.core": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework#core-v3.0.0-pre.2"
  }
}
```

解析后核对锁文件的来源和修订，确认实际目录下的 `package.json` 为 `com.nexusframework.core@3.0.0-pre.2`。调用方程序集引用 `NexusFramework`。完整接入 AI 时，直接使用同版 `Release/ai-v0.1.0-pre.1/upm/ai.json` 中的三项依赖。

## 更新与回退

从 `3.0.0-pre.1` 升级时，先核对其他 NF 包的精确依赖。旧 All 与 GAS 组合仍使用原版本。若项目依赖该组合，保留原清单并在独立工程验证本版。回退时恢复原清单、锁文件和对应的调用代码，重新解析并核对版本。用过本地 `file:` 路径时也要恢复原源码目录。

## 依赖与要求

| 项 | 要求 |
|---|---|
| Unity | 2022.3.0f1 或更高 |
| 第三方依赖 | 无；使用 Unity 内置 JSON 模块 `1.0.0` |

## 最小示例

以下为 2.1.0 的历史示例，当前接入方式见同包的用法知识。

```csharp
using NexusFramework;
using NexusFramework.DataCarrier;
using UnityEngine;

// 位置是每个载体独有的字段，用可序列化 Trait 保存，而不是作为架构全局属性。
[System.Serializable]
public sealed class PositionTrait : DataTrait
{
    public Vector3 Position;
}

// 这个 Model 保存本会话的玩家句柄，不负责持久化位置或跨会话解析编号。
public sealed class PlayerModel : AbstractModel
{
    public int PlayerCarrier { get; set; }

    protected override void OnInit() { }
}

public sealed class PlayerService : AbstractService
{
    public int PlayerCarrier { get; private set; }

    protected override void OnInit() { }

    // 把创建与初始化集中在服务中，场景脚本只读结果并接入标签与表现。
    public void CreatePlayer()
    {
        var carriers = this.GetService<ICarrierService>();
        PlayerCarrier = carriers.CreateCarrier("core:player");
        // 用 JSON 描述写入初始位置 (1, 1, 1)；它不是后续实时修改 Trait 的方式。
        carriers.AddTrait(PlayerCarrier, typeof(PositionTrait),
            JsonUtility.ToJson(new PositionTrait { Position = Vector3.one }));
        this.GetModel<PlayerModel>().PlayerCarrier = PlayerCarrier;
    }

    protected override void OnDeinit() { }
}

public sealed class GameArchitecture : Architecture
{
    public override string ArchitectureType => "Game";

    // 工厂通过此公开构造器传入架构编号；编号与玩家的运行时句柄无关。
    public GameArchitecture(byte instanceId) : base(instanceId) { }

    protected override void RegisterComponents()
    {
        RegisterCoreDefaults();
        RegisterModel(new PlayerModel());
        RegisterService(new PlayerService());
    }

    // 组件已经初始化，在架构启动钩子创建玩家，确保工厂返回后可读。
    protected override void OnInit() => GetService<PlayerService>().CreatePlayer();
}

public sealed class GameBootstrap : MonoBehaviour
{
    private IArchitecture mArchitecture;
    private IUnRegister mTagSubscription;

    private void Awake()
    {
        ArchitectureFactory.RegisterArchitecture<GameArchitecture>("Game");
        mArchitecture = ArchitectureFactory.CreateArchitecture("Game");
        if (mArchitecture == null) return;

        // 先订阅 Tag 变更，再向实时服务写入标签，避免错过同步通知。
        mTagSubscription = mArchitecture.RegisterEvent<CarrierTagAddedEvent>(
            e => Debug.Log($"carrier {e.Carrier} +tag {e.Key}"));

        var service = mArchitecture.GetService<PlayerService>();
        // 读取该玩家的 Trait 快照副本；改这个对象不会回写载体。
        var trait = mArchitecture.GetService<ICarrierService>()
            .GetTrait<PositionTrait>(service.PlayerCarrier);
        Debug.Log(trait.Position);

        mArchitecture.GetService<ITagService>().AddTag(service.PlayerCarrier, "entity.player");
    }

    private void OnDestroy()
    {
        // 先注销场景监听，再由同一个工厂关闭它拥有的架构。
        mTagSubscription?.UnRegister();
        if (mArchitecture != null)
            ArchitectureFactory.DestroyArchitecture(mArchitecture.ArchitectureId);
    }
}
```

## 核心概念

- **Architecture**：服务、模型与工具的顶层容器，负责生命周期（Initialize / Pause / Resume / Shutdown）与事件分发。
- **Service / Model / Utility**：按权限分层注册的业务组件，统一实现 `ICanInit`，由容器在架构 `OnInit()` 之前初始化；组件依赖声明不保证初始化顺序。
- **Carrier / Trait**：多实例数据容器。Carrier 实例是架构内唯一的 `int` 句柄，Trait 按 `typeof(T)` 精确挂载。
- **Tag**：点分层字符串（如 `entity.player`），支持父子层级匹配；由 `ITagService` 独立管理。
- **Identity** 通过 `GetService<IIDService>()` 取得。架构内按域分配 ID，Carrier 实例按类型分域，保留域对普通调用方只读。旧版 `2.1.0` 使用 `IIdService`，迁移见 [API 迁移](https://github.com/FengLiuli/NexusFramework/blob/core-v2.2.0/docs/designs/D015-core-service-composition.md#公开-api-迁移)。

## 关键约束

- `ArchitectureFactory` 通过 `Activator.CreateInstance(type, byte)` 创建架构，子类必须有 `public` 的 `(byte instanceId)` 构造函数。
- `CreateArchitecture` 返回前已经调用 `Initialize()`；直接 `new` 架构则必须自行调用 `Initialize()`。
- Carrier 实例是 `int` 句柄，只在所属架构内有效，`0` 表示无效；不同架构的 id 可以重复。
- Carrier 类型键是命名空间化字符串（如 `core:player`）；Tag 是点分层字符串（如 `entity.player`）。
- `ICarrierService` 和 `ITagService` 是普通服务契约，通过 `GetService<T>()` 获取。
- `ArchitectureAfterShutdownEvent` 仅在正常关闭成功后通知仍有效的订阅。此时组件已解绑，依赖组件的收尾请使用 `ArchitectureBeforeShutdownEvent`。

## 托管载体的定义引用

本节按 Core `3.0.0-pre.2` 的公开 API 编写。

```csharp
using NexusFramework.DataCarrier;

public struct ItemDomain : IIdRefDomain
{
    public string Name => "game.items";
}

[System.Serializable]
public sealed class Loadout : DataTrait
{
    public int Level;
    public NumericData Health;
    public System.Collections.Generic.List<int> Runes;
    public IdRef<ItemDomain> Main, Other;
}
```

从当前架构取得 `IIDService` 实例 `ids`，调用 `ids.Intern(IdRef<ItemDomain>.Domain, key)`
为定义登记稳定键。用返回的正整数构造 `new IdRef<ItemDomain>(id)`。
同一声明可以在多个 Trait 复用。域标记只说明查哪个域，登记和授权仍遵守 ID 服务的约定。
跨架构时重新查键，禁止把旧会话的整数直接交给新会话。

`GetTrait<T>` 的副本保留本会话编号和数值双值。`BaseCarrierService.SerializeCarrier`
在副本上清空引用编号并保存字段名、域和键。重建目录后再调用 `DeserializeCarrier`。
字段缺失、重复、域不符或键已失效时，该字段恢复为 0 并给出警告。空引用保留 0。
字段改名或迁移域时，需要显式转换旧档。普通整数按原值保留。

自动处理限于 Unity 可序列化的直接实例字段，包括基类字段和带 `[SerializeField]` 的私有字段。
嵌套对象、数组和列表内的引用需要项目显式处理。实现 `IIdRefTrait` 的类型仍由手工回调完整处理，
自行校验域与顺序。单独调用 `ToJson()` 是同会话的数据描述，不能替代载体存档。
泛型载体接口仍要求 `class, IDataTrait`。该路径仅在托管 Core 上验证。

## 绑定一次性和持续表现

Core 提供 `NexusFramework.ICueHandler<T>` 和 `CueBinding<T>`。项目用结构体传递表现参数，
在 `Present` 中播放一次或更新现有表现，在 `Clear` 中释放这个处理器拥有的资源。

```csharp
// DoorOpened 和 Rain 是项目定义的结构体。weather 保存实际雨量。
using var door = new CueBinding<DoorOpened>();
using var rain = new CueBinding<Rain>(() => new Rain(weather.Amount));
var subscription = architecture.RegisterEvent<DoorOpened>(door.Present);
try
{
    door.Bind(speaker);
    rain.Bind(rainView);  // 立即读取当前雨量
    // 玩法改变雨量后调用 rain.Refresh()，重复刷新不会重复结算。
}
finally
{
    subscription.UnRegister();
}
```

让两个绑定和订阅存活到视图退出。单个绑定只持有一个处理器。重复绑定同一实例不会重播。
替换先清理旧处理器，旧视图随后调用 `Unbind(oldView)` 不影响新视图。迟绑定不补发事件。
处理器和状态读取异常由 Core 记录。游戏负责结算、时间和多来源状态，表现无需 Controller。
完整生命周期示例见仓库 `Tools/CoreContracts/CueContracts.cs`。

## 文档与链接

- [CHANGELOG.md](./CHANGELOG.md)
- [Core 运行时设计](https://github.com/FengLiuli/NexusFramework/blob/core-v2.2.0/docs/designs/D010-core-runtime.md)
- [Core 接入指南](https://github.com/FengLiuli/NexusFramework/blob/core-v2.2.0/docs/guides/G002-core-quickstart.md)
- [UPM 包与发布设计](https://github.com/FengLiuli/NexusFramework/blob/core-v2.2.0/docs/designs/D013-package-release.md)

## 过渡 API

<!-- BEGIN TRANSITIONAL APIS（由扫描器生成，勿手改） -->

## Transitional APIs

| Deprecated API | Replacement | Since | Remove in |
|---|---|---|---|

<!-- END TRANSITIONAL APIS -->

## 与关联包的兼容关系

| 关联包 | 版本 | 说明 |
|---|---|---|
| `com.nexusframework.ecs` | 0.3.0-pre.2 | 依赖 Core 3.0.0-pre.2，提供缓冲 Trait |
| `com.nexusframework.ai` | 0.1.0-pre.1 | 依赖 Core 3.0.0-pre.2 和 ECS 0.3.0-pre.2 |
| `com.nexusframework.gas` | 3.0.0-pre.1 | 历史组合，依赖 Core 3.0.0-pre.1 和 ECS 0.3.0-pre.1 |
| `com.nexusframework.gas` | 2.1.0 | 历史组合，依赖 Core 2.1.0 |

混合本地和 Git 依赖时，请用实际 Git 提交、包版本和锁文件确认来源。
