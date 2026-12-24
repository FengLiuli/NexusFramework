# NexusFramework ECS

**0.3.0-pre.2** · [Git 安装依赖](https://github.com/FengLiuli/NexusFramework/blob/ecs-v0.3.0-pre.2/Release/ai-v0.1.0-pre.1/upm/ecs.json) · [用法与知识](Documentation~/index.md) · [变更记录](CHANGELOG.md)

ECS 提供载体、来源贡献、项目 System、帧级批次写入、逐项回执和快照读取。本版支持项目登记自定义缓冲 Trait。可与 Core 单独使用，AI 是该接口的一个使用方。

## 安装与验证

面向 Unity 2022.3。先保存 `Packages/manifest.json` 和 `Packages/packages-lock.json`。使用已发布标签时，将 `Release/ai-v0.1.0-pre.1/upm/ecs.json` 的两项依赖一起合入 `dependencies`。本地源码可用 `python -I Tools/generate-upm-manifest.py ecs` 生成等价的本地片段。需要 AI 时改用同目录的 `ai.json` 或生成器的 `ai` 选项。

核对锁文件中的来源和修订，以及实际解析出的 Core `3.0.0-pre.2` 和 ECS `0.3.0-pre.2`。项目程序集引用 `NexusFramework`、`NexusFramework.ECS` 和 `Unity.Entities`。按下文登记并挂载缓冲，写入一行后，后序 System 应能在同批读到这一行，外部 `GetTrait` 要等下一次成功开帧。

## 更新与回退

从 `0.3.0-pre.1` 升级时同时更新 Core。原有数值 Trait 继续走原路径，项目可按需新增缓冲。旧 All 与 GAS 的版本和依赖保持原样，战斗执行层由 GAS 提供。本次三包组合无需 GAS。回退前先移除依赖缓冲接口的 AI 与项目调用，再恢复原清单、锁文件和本地源码，重开工程核对依赖并重建宿主。

## 在独立架构中注册项目系统

通过 `ECSRuntimeService.RegisterSystem<T>` 登记项目系统。为自己的 `SystemBase` 标记
`[DisableAutoCreation]`，在第一次 `TryBeginFrame` 前向本架构登记。通过 `after` 指定前置系统类型。
同一类型只能登记一次。缺少依赖或依赖成环时，第一次开帧会拒绝启动。成功开帧后顺序固定。

```csharp
runtime.RegisterSystem<MoveSystem>(
    prepare: (system, frame) => system.Elapsed = frame.ElapsedSeconds,
    collect: (system, frame) => frame.SetBaseValue<PositionTrait>(id, "x", system.X),
    after: new[] { typeof(InputSystem) });
```

宿主须先用 `ECSCarrierService.RegisterAttributeSet<PositionTrait>` 登记字段和投影，再按批次挂载。
项目系统由当前 World 创建、更新和释放。每次 `EndFrame` 先执行一次普通批次和已有内置扩展，
再按顺序执行各项目系统。每个系统更新后完成已跟踪的作业，才调用其 `collect`。
项目负责归并未交给 World 跟踪的作业和释放自己的资源。系统间的同步成本需要按目标设备复测。

在回调中通过 `ECSSystemFrame` 读取权威值或写入本次变化。帧结束后不可继续使用该对象。
`SetContribution<T>` 按完整的来源键（例如 `sample:gear`）添加或替换一项修改，传入 null 撤销。永久修改作用于基础值，
随后由现有计算器汇总来源。已变化的字段会进入候选，即使当帧没有公开请求。
外部代码在下一次开帧时才能读到已发布结果。项目直接修改普通 ECS 组件时要显式投影需要公开的字段。
系统抛出异常后，本轮不发布，已封口的请求收到 `PublicationFailed`，该架构停止后续写入。
旧快照仍可读不代表内部操作已经回滚。

可运行示例见仓库 `Assets/Tests/ECSExternalHost/RegisteredSystemTests.cs`。

## 为载体登记项目缓冲

项目程序集引用 `NexusFramework`、`NexusFramework.ECS` 和 `Unity.Entities`。在本架构创建 World 后、
第一次成功开帧前，由所属线程调用 `ECSCarrierService.RegisterBufferTrait`。例如，项目可为每个观察者保存一组距离结果。

```csharp
using System;
using System.Linq;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using Unity.Entities;

[Serializable] public struct Distance : IBufferElementData { public int Target, Value; }

[Serializable]
public sealed class Distances : DataTrait
{
    public Distance[] Items;

    public static bool Register(ECSCarrierService store) =>
        store.RegisterBufferTrait<Distances, Distance>(rows => new Distances { Items = rows.ToArray() });
}
```

同一 World 中，每个元素类型和每个 Trait 类型只能登记一次。数值和缓冲登记互斥。
时机不符、类型不支持、登记冲突或投影委托为 null 时返回 false。

- 投影类须为非抽象的普通托管类，具有无参构造，并能用 `ToJson` 和 `FromJson` 往返。不支持 `UnityEngine.Object`。
- 元素须由 Entities 识别。`Unity.Entities`、`NexusFramework.ECS` 和当前 World 内置扩展所在程序集的缓冲保留给各自模块。
  若先登记某程序集的缓冲，再尝试安装同程序集的内置扩展，安装会在初始化前抛出 `InvalidOperationException`。
- 仅支持随根回收的普通缓冲。清理组件、可禁用组件、引用计数组件需要额外的生命周期管理，不能登记。
  为保证副本隔离，元素不能依赖指针或共享存储。登记时按 Entities 类型信息拒绝不可按块序列化的类型，
  以及含 `Entity`、原生容器、Blob 资产引用或 Unity 对象引用的类型。

开帧后通过 `Submit` 提交 `CarrierOperation.AddTrait(target, typeof(Distances))` 挂载空缓冲。
不接受序列化初值，也不会接管其他系统已有的同型缓冲。`RemoveTrait` 和销毁载体都回收挂载，重挂从空开始。

在每次 `prepare` 或 `collect` 内使用当次传入的 `ECSSystemFrame`。
`GetBufferCarrierIds<Distance>()` 返回当前挂载的 ID 副本，顺序未指定。
`TryReadBuffer<Distance>(id, out var rows)` 复制当前内容，空缓冲也能读成功。
`TryWriteBuffer(id, rows)` 复制整个数组并替换内容，空数组保留挂载，null 写入失败。
回调结束、类型未登记或缺少挂载时，查询返回空数组，读写返回 false。请勿绕过这些入口直接改动载体缓冲。

写入对同帧后续系统立即可见。投影在封口时接收只读副本，须返回与登记类型完全一致的非空实例。
投影抛错或结果类型错误会使该帧发布失败。下一次成功开帧后，外部通过 `GetTrait<Distances>` 读取快照副本，
通过 `FindCarriersWithTrait<Distances>` 查询已发布的挂载。

<!-- BEGIN TRANSITIONAL APIS (generated) -->

## Transitional APIs

| Deprecated API | Replacement | Since | Remove in |
|---|---|---|---|
<!-- END TRANSITIONAL APIS -->
