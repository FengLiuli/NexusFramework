# P004 / R012 可变引用隔离验收

基线：本地集成提交 `a2cbd4e8462eeab07a9e2f0b5565dd8f1774b010` 加 [本轮测试](../implementations/core-r012-reference-isolation.md)，未修改生产实现。Windows Unity `2022.3.62f2c1`，2026-12-11，在协调工作区用批处理运行 EditMode，筛选 `CarrierTraitSerializationTests`、`CarrierSnapshotTests` 和 `CarrierMmcTests`。

- 最终 NUnit：**46/46 通过，0 失败、0 跳过、0 不确定**，进程退出码 0。枚举读副本断言加入后已整组复验；最终证据位于本机 `Temp/p004-core-reference-final.xml` 和 `Temp/p004-core-reference-final.log`。
- 新增 `GetTrait_MutableCollectionIsIsolatedFromStorageAndOtherReads`：从序列化描述挂载后修改原始对象，第一次读取仍见原值；再修改第一次读回的列表，第二份读副本和 `GetAllTraits` 返回的副本均不变。清空枚举返回的列表也不会改变存储。
- 既有可控帧用例同时通过：受理后修改调用方的修改项数组，不影响最终发布的数值。重复挂载、快照发布和 MMC 阶段顺序的专项结果亦纳入以上计数。

上述历史结果仅覆盖默认托管 Core 的序列化描述及集合读副本、可控帧修改项输入；不外推到 Unity 资产对象、自定义序列化、所有公开读写入口或生产 ECS 后端。未重跑全量 EditMode、PlayMode 或 Player。

## 2026-12-12 增量

基线 `f52c54c` 加本轮测试。Unity EditMode `Logs/p004-export-red.xml` 中以下两例通过，不计入历史 46/46；该轮两项失败均在 Editor 导出。最终 `Logs/p004-closure-all.xml` 中序列化 13、快照 8、MMC 27，合计 48/48 通过。

- `CarrierTraitSerializationTests.ScriptableObjectTrait_CustomSerializedReadsCannotBypassMmcOrTrackLaterWrites`：直接读与枚举读分别改嵌套值为 -1 和 99，服务应仍读 40；MMC 加 2 后应即时读 42，两份旧副本应仍为 -1 和 99。只验证运行时对象和该自定义往返实现，不含项目资产引用。
- `CarrierSnapshotTests.BatchReceipt_ProducerBufferReuseCannotChangePublishedResults`：在完成通知内将原数组改为取消，回调保留的结果及后续回执读取仍应成功，句柄为 0；若视图可转为 `IList<T>`，下标写入应被拒绝。验证 Core 回执，不代替 ECS 发布测试。

[AC-R012-10 静态核对](../requirements/R012-core-service-composition.md#公开-api-迁移)：比较 `Assets/NexusFramework` 下四个 `core-v2.*` 标签至 `f52c54c` 的 C# 声明差异，复查接口、显式实现、扩展方法接收者和结果判定。排除内部 `ICarrierIndexOwner.SetOwner`、`TagRuntimeIndex` 与文件搬迁；未以旧客户端编译或运行验证兼容性。
