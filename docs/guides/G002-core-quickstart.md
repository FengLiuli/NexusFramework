# G002 Core 接入：架构、Carrier 与 Tag

## 内容清单

最后编辑版本：2.1.0

适用性：Core `2.1.0`。从 2.0.0 升级请先查看 [API 迁移说明](../implementations/I002-core-service-composition.md#api-迁移与-core-示例)。

| 内容 | 状态 | 依据 |
|---|---|---|
| Core 示例与宿主验证 | 正在进行 | API 已按源码核对；本示例未在新工程执行。 |

## 前置条件

按[安装指南](G001-install-and-release.md#install)安装 Core。以下代码放到宿主工程的 `CoreQuickStart.cs`，把 `CoreQuickStart` 挂到一个启用的 GameObject 后进入 Play Mode。

```csharp
using NexusFramework;
using NexusFramework.DataCarrier;
using UnityEngine;

public sealed class PlayerArchitecture : Architecture
{
    public override string ArchitectureType => "Example.Player";

    protected override void RegisterComponents() => RegisterCoreDefaults();
}

public sealed class CoreQuickStart : MonoBehaviour
{
    private PlayerArchitecture architecture;

    private void Awake()
    {
        architecture = new PlayerArchitecture();
        architecture.Initialize();

        var carriers = architecture.GetService<ICarrierService>();
        var player = carriers.CreateCarrier("example:player");
        carriers.AddTrait(player, typeof(PlayerPositionTrait),
            JsonUtility.ToJson(new PlayerPositionTrait { Position = Vector3.one }));

        var tags = architecture.GetService<ITagService>();
        tags.AddTag(player, "entity.player");
        var position = carriers.GetTrait<PlayerPositionTrait>(player).Position;
        Debug.Log($"Player position: {position}; Tagged: {tags.HasTag(player, "entity.player")}");
    }

    private void OnDestroy() => architecture?.Dispose();
}

[System.Serializable]
public sealed class PlayerPositionTrait : DataTrait
{
    public Vector3 Position;
}
```

预期 Console 显示位置 `(1, 1, 1)`（具体小数格式由 Unity 决定）和 `Tagged: True`。若改为通过 `ArchitectureFactory` 创建，提供公开的 `(byte instanceId)` 构造器并转交给 `base(instanceId)`；工厂返回时已初始化，用同一工厂销毁，不混用两套生命周期。

## 下一步

- 单个载体用 `DestroyCarrier` 清理；需要反查时按业务关系选择一对一或分组索引，不扫描全量 Carrier 作为默认办法。
- 架构内的一份共享状态用 Model；每个对象各一份的数据用 Trait。写操作可经 Command，读操作经 Query；事件订阅随使用方解除，关闭前收尾监听 `ArchitectureBeforeShutdownEvent`。
- `example:player` 是类型键，`entity.player` 是层级 Tag，`player` 则是运行时句柄，三者不能互换。不要把句柄写成跨存档或跨架构的标识。

[设计](../designs/D010-core-runtime.md) · [范例覆盖与执行记录](../tests/T005-project-verification.md#core-checks)
