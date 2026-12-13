# P004 / R012 可变引用隔离回归

本次不改生产实现。`BaseCarrierService.AddTrait` 从序列化描述新建服务拥有的 Trait，`GetTrait<T>` 经序列化往返创建读副本；现有测试只对标量修改和重复挂载直接取证。在 `CarrierTraitSerializationTests` 增加一个含 `List<int>` 的可序列化 Trait，独立修改调用方对象、第一次 `GetTrait<T>` 读回的列表和 `GetAllTraits` 枚举返回的列表，检查各份读副本及重新读取的存储内容不受影响。

本切片只覆盖默认托管 Core、可序列化托管集合及描述输入。Unity 资产引用、自定义序列化持有的对象和生产 ECS 后端不在这条用例的证明范围内。可控帧受理后修改参数数组的对照沿用 `CarrierSnapshotTests`。

## 2026-12-12 补充：自定义读副本与批次回执

- `CarrierTraitSerializationTests` 通过 `ICarrierService.AddTrait` 直接传描述。`RuntimeStatsTestTrait` 是运行时 `ScriptableObjectDataTrait`，以 `ToJson` / `FromJson` 显式读写不由 Unity 自动序列化的嵌套数值对象。修改两条查询路径的结果后，用 `TryGetValue` 与真实 `ModifyValue` 检查服务当前值，再反查旧副本。`finally` 释放临时读副本，存储实例由架构清理。这个例子不涉及外部资产，也不保证自定义实现主动共享的外部对象可隔离。
- `CarrierSnapshotTests` 直接用带回执的 `CarrierBatchResult.Queued` 和 `CarrierBatchCompletion.Complete`。完成监听器保留结果视图并复用生产者数组；在回调外断言，避免监听器异常被框架捕获后造成误判。另检查结果经 `IList<T>` 暴露时不可改写，并用成功但无载体句柄的结果区分状态与 ID。

公开 API 核对及迁移补充见 [R012](../requirements/R012-core-service-composition.md#公开-api-迁移)，执行状态见[专项验收](../tests/core-r012-reference-isolation.md)。
