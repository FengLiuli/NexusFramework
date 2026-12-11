# I020 ECS 延迟关闭接入

最后编辑版本：未发布

对应 [D017](../designs/D017-architecture-deferred-shutdown.md) 与 [I018 接入探针](I018-ecs-deferred-shutdown-probe.md)。

## 改动范围

修改 6 个源码文件，无新增或删除源码文件，不计文档。

| 文件 | 职责 |
|---|---|
| [Core AssemblyInfo](../../Assets/NexusFramework/AssemblyInfo.cs) | 向正式 `NexusFramework.ECS` 运行时程序集开放内部访问，不增加 Core 对 ECS 的引用。 |
| [FrameworkArchitecture](../../Assets/NexusFramework/FrameworkArchitecture.cs) | 持有同步执行／通知作用域；受控派发保留事件监听快照；复用 IOC 身份和关闭准备顺序。 |
| [ECSRuntimeService](../../Assets/NexusFramework.ECS/ECSRuntimeService.cs) | 选择架构内部接入或自定义宿主的旧协调路径。负责 ECS 装配、关闭准备、World 生命周期和帧事件派发门禁。 |
| [ECSRuntimeService.Frames](../../Assets/NexusFramework.ECS/ECSRuntimeService.Frames.cs) | 整批发布作为一次通知；输入冻结和封口执行作为执行，故障结算保留嵌套通知。 |
| [BattleRuntime](../../Assets/NexusFramework.ECS/Battle/BattleRuntime.cs) | 经运行时读取关闭意图、派发已受理的战斗通知，不自行持有协调接口。 |
| [ECSWorldExtensionTests](../../Assets/Tests/ECSCarrier/ECSWorldExtensionTests.cs) | 帧发布探针接入实际运行时派发路径，增加监听快照和发布异常退出夹具。 |

`TryBeginFrame` → `Architecture` 通知范围 → `PublishCandidate` → 对外换版、派发回执／载体事件／扩展消息和回收待释放的 ID → 退出范围并处理待关闭请求 → 判断是否开帧。公开 `SendEvent` 继续挡住关闭后新发起的事件。正常关闭准备在反初始化前取消未发布回执；启动失败不执行正常关闭准备。`Architecture` 保有待关闭请求与清理时序，ECS 保有帧数据与 World。

扩展发布抛出异常且没有待关闭请求时，运行时进入故障终态、结算未发布工作，并重抛原异常；已有快照与回执不撤回。已有待关闭请求则由正常关闭准备取消未发布工作。

保留旧公开协调接口、Config 和工厂路径。未继承 `Architecture` 或显式重实现协调接口的宿主仍按旧协调路径接入；运行时在装配时检查接口映射，不在帧热路反射。未改 UPM 发布版本，迁移后的 ECS 需要与含本次内部接入的 Core 一起交付，不能混用旧版 Core 二进制。
