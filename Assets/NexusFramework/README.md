# NexusFramework Core

最后编辑版本：2.2.0

**从旧版升级时请核对 API 迁移说明。** 现行示例与迁移见 [Core 指南](https://github.com/FengLiuli/NexusFramework/blob/core-v2.2.0/docs/guides/G002-core-quickstart.md)和[安装指南](https://github.com/FengLiuli/NexusFramework/blob/core-v2.2.0/docs/guides/G001-install-and-release.md)。

**从 2.0.0 升级需迁移公共 API。** 参见 [2.1.0 变更日志](./CHANGELOG.md)及[迁移表](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/docs/implementations/I002-core-service-composition.md#api-迁移与-core-示例)。

`com.nexusframework.core` —— 模块化 MVCS + CQRS 游戏框架核心，提供架构生命周期、服务/模型容器、事件、数据载体（Carrier / Trait）、Tag 与 Identity 子系统。

## 安装

要求 Unity 2022.3.0f1 或更高版本。UPM 只支持精确版本，不支持 `^`、`~` 或范围表达式。

在宿主工程的 `Packages/manifest.json` 中添加：

键是 Core 的 UPM 包名。`?path=` 指向仓库里的 Core 包目录，`#core-v2.2.0` 固定发布标签；把这条依赖合并到现有 `dependencies` 中。

```json
{
  "dependencies": {
    "com.nexusframework.core": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework#core-v2.2.0"
  }
}
```

将 `#core-v2.2.0` 替换为目标版本 tag（命名规则：`core-v<version>`）。同一仓库的 GAS 包必须单独声明，UPM 不会根据 `?path=` 自动解析同仓库依赖。

## 依赖与要求

| 项 | 要求 |
|---|---|
| Unity | 2022.3.0f1 或更高 |
| 第三方依赖 | 无；使用 Unity 内置 JSON 模块 `1.0.0` |

## 最小示例

以下为 2.1.0 的历史示例；2.2.0 请使用上方固定版本的 Core 指南。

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
- **Identity**：架构内按域分配 ID，保留域对普通调用方只读。已发布的 `2.1.0` 用 `GetService<IIdService>()`；P002 未发布工作区改用 `GetService<IIDService>()`，并将 Carrier 实例按类型分域。见 [API 迁移](https://github.com/FengLiuli/NexusFramework/blob/core-v2.2.0/docs/designs/D015-core-service-composition.md#公开-api-迁移)。

## 关键约束

- `ArchitectureFactory` 通过 `Activator.CreateInstance(type, byte)` 创建架构，子类必须有 `public` 的 `(byte instanceId)` 构造函数。
- `CreateArchitecture` 返回前已经调用 `Initialize()`；直接 `new` 架构则必须自行调用 `Initialize()`。
- Carrier 实例是 `int` 句柄，只在所属架构内有效，`0` 表示无效；不同架构的 id 可以重复。
- Carrier 类型键是命名空间化字符串（如 `core:player`）；Tag 是点分层字符串（如 `entity.player`）。
- `ICarrierService` 和 `ITagService` 是普通服务契约，通过 `GetService<T>()` 获取。
- `ArchitectureAfterShutdownEvent` 仅在正常关闭成功后通知仍有效的订阅。此时组件已解绑，依赖组件的收尾请使用 `ArchitectureBeforeShutdownEvent`。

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
| `com.nexusframework.gas` | 2.1.0 | 精确依赖 Core 2.1.0；仓库回归环境 Unity 2022.3.62f2c1 |
