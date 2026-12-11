# I015 Core 延迟关闭首切探针

最后编辑版本：未发布

对应 [D017](../designs/D017-architecture-deferred-shutdown.md)。本记录仅描述验证夹具的实现，不代表 D017 已落地。

## 改动范围

探针实现共 2 个新增文件、0 修改、0 删除（不计本文与独立验收记录）。未修改运行时代码或设计契约。

| 文件 | 类型与职责 |
|---|---|
| [`DeferredShutdownProbeTests.cs`](../../Assets/Tests/Core/DeferredShutdownProbeTests.cs) | `DeferredShutdownProbeTests` 使用实际 Core 默认装配；`ProbeArchitecture` 记录关闭次数与关闭钩子观察值；`ProbeCommand`、`ProbeQuery`、`ProbeEvent` 复用现有架构消息入口。 |
| [`DeferredShutdownProbeTests.cs.meta`](../../Assets/Tests/Core/DeferredShutdownProbeTests.cs.meta) | 固定 Unity 脚本资源标识。 |

## 调用链与状态归属

- Carrier 路径：`BaseCarrierService.Submit` → `CarrierBatchExecutor` → 两次 `DestroyCarrier` → `CarrierDestroyedEvent` → `RequestShutdown`。夹具通过 `IIDService.IsAlive` 读取对应载体分域，用 `OnShutdown` 观察批次回收是否已经完成，不访问私有字段或替换 ID 服务。
- 消息路径：`SendQuery` → `SendCommand` → `SendEvent` → `RequestShutdown`。查询在命令返回后向外抛出原异常，关闭顺序由宿主钩子记录。
- 两条路径各保留直接调用与显式 `ProtectExecution()` 的对照。保护深度、关闭请求与清理由生产 `Architecture` 管理；夹具不新增作用域、入口门禁或生命周期接口。
