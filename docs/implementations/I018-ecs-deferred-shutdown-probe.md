# I018 ECS 延迟关闭接入探针

最后编辑版本：未发布

对应 [D017](../designs/D017-architecture-deferred-shutdown.md)。仅新增验证夹具逻辑，未修改 Core、ECS 或 GAS 生产代码。

## 改动范围与调用链

源码共修改 1 个文件，新增和删除均为 0（不计文档）。[`ECSWorldExtensionTests`](../../Assets/Tests/ECSCarrier/ECSWorldExtensionTests.cs) 扩充已有的 `ICarrierWorldExtension` 测试夹具，在真实帧发布链内记录首个回执请求关闭、后续回执、已发布 Tag 事件、扩展发布和未发布工作取消。扩展探针分别用旧协调接口的受保护事件入口和公共 `SendEvent` 派发同一种事件，不改变运行时控制流。待关闭状态与清理由 `Architecture` 管理，快照换版、派发和未发布工作由 `ECSRuntimeService` 管理。
