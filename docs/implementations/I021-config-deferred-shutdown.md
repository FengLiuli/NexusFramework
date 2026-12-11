# I021 Config 数据包注册的延迟关闭接入

最后编辑版本：未发布。共同基线：`493d8071b9aac831f8a74af9472815b2b8342387`。设计：[D017](../designs/D017-architecture-deferred-shutdown.md)。

## 迁移前的边界

`TableModel.RegisterDataPack` 先检查重入和宿主就绪状态，再通过旧协调接口 `ProtectExecution()` 建立覆盖整包的同步范围。包声明读取、数据源和解码器回调、逐表结算均在范围内；`finally` 先复位 `mRegistering`，旧范围才退出并补做排队的关闭。迁移前在独立的 Config 测试程序集中扩展 `TableModelTests`，用真实 `Architecture` 宿主的 `RequestShutdown` 记录这些时序；对照阶段未改动生产路径。

## 接入后的调用链

`RegisterDataPack` 保留原诊断优先级：先拒绝重入，再检查初始化、宿主关闭状态和空声明。默认宿主通过现有 `Architecture.RunExtensionExecution<T>` 执行 `RegisterDataPackCore`；架构负责进入、退出和退出后排队关闭的结算。`RegisterDataPackCore` 仍持有包归属、优先级、逐表结果及 `mRegistering`，且在返回或抛异常前先通过 `finally` 复位标记。该范围从首次读取声明开始，覆盖逐表提交和生成结果，未缩到单张表。

沿用 ECS 的接口映射判定：继承默认协调实现的 `Architecture` 使用受控桥；重实现协调接口的派生宿主和非 `Architecture` 的协调宿主仍读取旧 `IsClosing` 并使用旧 `ProtectExecution()`。未提供协调的外部宿主保持原有行为，不增设保护或拒绝条件。旧接口不退役，不新增公开 API；包级拒绝、包受理后保留标识和优先级、失败表不连带其他表等策略不变。

## 文件清单

本实现切片共 4 个文件（新增 1、修改 3、删除 0；独立验收记录不计入）：

| 文件 | 类型与职责 |
| --- | --- |
| [`TableModel.cs`](../../Assets/NexusFramework.Config/TableModel.cs) | `TableModel` 增加宿主分流；把原整包工作提取为私有方法，复用同一注册和结算逻辑。 |
| [`AssemblyInfo.cs`](../../Assets/NexusFramework/AssemblyInfo.cs) | Core 仅追加 Config 友元声明，复用原桥和关闭标记；不改 Core 逻辑。 |
| [`TableModelTests.cs`](../../Assets/Tests/ConfigDataPacks/TableModelTests.cs) | 扩展 Config 独立测试程序集，增加默认宿主关闭时序及显式重实现旧协调接口的探针。 |
| 本文 | 记录迁移边界、宿主兼容性和文件职责。 |
