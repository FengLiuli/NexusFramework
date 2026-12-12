# P004 / R012 可变引用隔离回归

本次不改生产实现。`BaseCarrierService.AddTrait` 从序列化描述新建服务拥有的 Trait，`GetTrait<T>` 经序列化往返创建读副本；现有测试只对标量修改和重复挂载直接取证。在 `CarrierTraitSerializationTests` 增加一个含 `List<int>` 的可序列化 Trait，独立修改调用方对象、第一次 `GetTrait<T>` 读回的列表和 `GetAllTraits` 枚举返回的列表，检查各份读副本及重新读取的存储内容不受影响。

本切片只覆盖默认托管 Core、可序列化托管集合及描述输入。Unity 资产引用、自定义序列化持有的对象和生产 ECS 后端不在这条用例的证明范围内。可控帧受理后修改参数数组的对照沿用 `CarrierSnapshotTests`。
