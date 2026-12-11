# T018 Core 延迟关闭首切验证

最后编辑版本：未发布

对应 [D017](../designs/D017-architecture-deferred-shutdown.md) 和 [I015](../implementations/I015-core-deferred-shutdown-probe.md)。本轮验证现有实现，不是 D017 新契约验收。

## 环境与步骤

- 2026-12-11，Windows，Unity `2022.3.62f2c1`，EditMode，工作区分支 `feat/ecs-carrier-foundation`。
- 使用 Unity Pipeline 重新编译，再运行 `unity command run_tests --mode editor --filter DeferredShutdownProbeTests --async_tests true`，从 `unity command test_status` 读取终态。
- 首次编译因探针误用 `CarrierBatchState.Realtime` 失败（`CS0117`）；改用 `CarrierBatchState.Executed` 后重编译通过。第一次编译失败时未启动测试。

## 对照结果

`DeferredShutdownProbeTests` 共 4 例：4 通过，0 失败，0 跳过。通过表示观测到下表现状，不表示关闭门禁已实现。

| 场景 | 对照预期与实测 |
|---|---|
| 直接提交两项载体销毁 | 首个 `CarrierDestroyedEvent` 中同步完成关闭；第二项销毁未成功，也未派发其事件；进入 `OnShutdown` 时两个载体 ID 尚未完成本批回收。回调再次提交被拒绝，但发生在实际清理之后。 |
| 在同一批次外使用现有 `ProtectExecution()` | 回调内请求排队，两项销毁都成功；第二项通知时两个 ID 仍在占用，进入 `OnShutdown` 时均已归还；退出保护后关闭一次。**关闭意图生效后的回调重入仍可以执行新提交**，返回 `Executed`。 |
| 直接调用 `SendQuery` → `SendCommand` → `SendEvent` | 事件内完成关闭，早于嵌套命令返回；查询原异常仍传出。 |
| 在外层查询使用现有 `ProtectExecution()` | 事件内请求排队；命令先返回，查询抛出时退出保护并关闭一次；调用方收到同一个查询异常实例。 |

## 结论与边界

现有机制足以复用最外层延期和异常退出收尾，但不会自动覆盖公开入口，也不会为 Base 批次拒绝关闭后的新提交。后续实现应区分已进入批次的内部步骤和回调发起的新工作，不需要为本场景另建关闭状态机。

未验证暂停／恢复、清理异常与业务异常同时出现、工厂及 ECS／Config 路径，也未运行完整 Core 回归。本轮无生产代码变更。
