# NexusFramework ECS

**0.3.0-pre.1** · [Git 安装依赖](https://github.com/FengLiuli/NexusFramework/blob/ecs-v0.3.0-pre.1/Release/upm/ecs.json) · [Atlas 用法知识](Documentation~/index.md)

整合分支已将战斗执行适配层移至 GAS 包。单独安装 ECS 可使用载体、来源贡献、项目 System 和快照。已有代码如直接使用战斗类型，需安装配套 GAS 包并在调用方引用 `NexusFramework.GAS.Execution`。旧版包的安装说明不包含这次变更。

NexusFramework ECS 为 Carrier 提供帧级批次写入、逐项回执和快照读取。它是开发中的预览包，需与 Core `3.0.0-pre.1` 配套。使用 GAS 时由 `GASArchitecture` 装配 ECS，不要重复装配或推进。

ECS 0.3.0-pre.1 可独立于 GAS 安装。使用战斗能力时增加 GAS 3.0.0-pre.1。

参见[当前快照指南](https://github.com/FengLiuli/NexusFramework/blob/main/docs/guides/G005-ecs-snapshot.md)、[安装指南](https://github.com/FengLiuli/NexusFramework/blob/main/docs/guides/G001-install-and-release.md)和[变更日志](./CHANGELOG.md)。

## 在独立架构中注册项目系统

当前工作树提供 `ECSRuntimeService.RegisterSystem<T>`。为自己的 `SystemBase` 标记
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

<!-- BEGIN TRANSITIONAL APIS (generated) -->

## Transitional APIs

| Deprecated API | Replacement | Since | Remove in |
|---|---|---|---|
<!-- END TRANSITIONAL APIS -->
