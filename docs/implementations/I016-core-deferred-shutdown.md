# I016 Core 延迟关闭首切

最后编辑版本：未发布

对应 [D017](../designs/D017-architecture-deferred-shutdown.md) 和 [I015 首切探针](I015-core-deferred-shutdown-probe.md)。

## 改动范围

首切共修改 4 个源码文件，无新增或删除源码文件，不计文档。未改 `IArchitecture`、`IArchitectureLifecycleCoordinator`、工厂接入方式或资源清理顺序。

| 文件 | 类型与职责 |
|---|---|
| [`FrameworkArchitecture.cs`](../../Assets/NexusFramework/FrameworkArchitecture.cs) | `Architecture` 自持保护深度和待完成请求；命令、查询自动进入执行边界，整次业务事件进入通知边界。开始关闭后拒绝新命令、查询，不派发新业务事件；生命周期事件由过渡路径直接派发，不套用公开业务事件的通知作用域，保留同步过渡重入的原有行为。 |
| [`BaseCarrierService.cs`](../../Assets/NexusFramework/Service/BaseCarrierService.cs) | 从冻结输入到 `ResumeReleases` 覆盖同批执行；输入冻结期间若已收到关闭请求，不受理该批。单独销毁也在归还 ID 后退出边界。批次调用内部销毁步骤，不重新受理。 |
| [`BaseTagService.cs`](../../Assets/NexusFramework/Service/BaseTagService.cs) | 对直接 Tag 写入及批量通知加入执行边界；Carrier 批次对默认 Tag 服务走内部添加步骤。受理后的既有通知走内部通知入口，不受新工作门禁拦截。 |
| [`DeferredShutdownProbeTests.cs`](../../Assets/Tests/Core/DeferredShutdownProbeTests.cs) | `DeferredShutdownProbeTests` 从旧行为探针转为新契约回归夹具；继续复用真实默认装配，`ProbeArchitecture` 可记录关闭及暂停／恢复钩子。 |

## 调用链与状态归属

`Submit` → 架构进入执行 → 冻结并受理输入 → 批次内部操作／事件 → 回收待归还的 ID → 架构退出执行并清理。回调重入公开 `Submit` 不因嵌套深度而放行。`SendQuery` → `SendCommand` → `SendEvent` 沿同一组深度嵌套；异常由原调用路径传出，清理错误独立记录到关闭请求。普通事件保留既有监听集合语义，不改 ECS 的快照派发方式。

暂停和恢复直接以已有过渡标记作为屏障：关闭请求可排队，过渡 `finally` 退出时检查待关闭请求。这不依赖为过渡通知另开一层保护范围，也不改变同步过渡重入规则。执行期间仍拒绝暂停／恢复；纯通知允许在未关闭时发起过渡。

## 边界与迁移

本切片不宣称所有服务直调写入均加入门禁；覆盖消息、Base Carrier 批次及其对应直调写入、类型注册、Trait 移除、单载体反序列化与 Base Tag 写入。已受理的单载体反序列化透过内部步骤恢复默认 Tag；默认组件在关闭前保留宿主自定义 `IArchitecture.SendEvent` 转发，排空时仅派发已受理操作的本地通知。自实现 `IArchitecture` 的宿主仍自行定义生命周期；替代 `ITagService` 继续用原公开契约，首切不增加扩展契约为其授予关闭后的通知权限。旧协调接口和 ECS、Config 现有接入保留。
