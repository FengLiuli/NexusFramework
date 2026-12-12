# P004 / R012 可变引用隔离验收

基线：本地集成提交 `a2cbd4e8462eeab07a9e2f0b5565dd8f1774b010` 加 [本轮测试](../implementations/core-r012-reference-isolation.md)，未修改生产实现。Windows Unity `2022.3.62f2c1`，2026-12-11，在协调工作区用批处理运行 EditMode，筛选 `CarrierTraitSerializationTests`、`CarrierSnapshotTests` 和 `CarrierMmcTests`。

- 最终 NUnit：**46/46 通过，0 失败、0 跳过、0 不确定**，进程退出码 0。枚举读副本断言加入后已整组复验；最终证据位于本机 `Temp/p004-core-reference-final.xml` 和 `Temp/p004-core-reference-final.log`。
- 新增 `GetTrait_MutableCollectionIsIsolatedFromStorageAndOtherReads`：从序列化描述挂载后修改原始对象，第一次读取仍见原值；再修改第一次读回的列表，第二份读副本和 `GetAllTraits` 返回的副本均不变。清空枚举返回的列表也不会改变存储。
- 既有可控帧用例同时通过：受理后修改调用方的修改项数组，不影响最终发布的数值。重复挂载、快照发布和 MMC 阶段顺序的专项结果亦纳入以上计数。

范围仅为默认托管 Core 的序列化描述及集合读副本、可控帧修改项输入；不外推到 Unity 资产对象、自定义序列化、所有公开读写入口或生产 ECS 后端。未重跑全量 EditMode、PlayMode 或 Player。
