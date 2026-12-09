# D010 Core 运行时设计

## 内容清单

最后编辑版本：2.0.0

核对基准：Core `2.0.0`，工作区源码基于 `43649f9`；运行证据见[项目测试](../tests/T005-project-verification.md)。P002 后的服务装配、域授权和 Carrier 分区以 [D015](D015-core-service-composition.md) 为准。

| 内容 | 状态 | 依据 |
|---|---|---|
| 架构与状态归属 | 已完成 | `43649f9`：FrameworkArchitecture.cs、ArchitectureFactory.cs 与权限接口源码；确认结构，不代表所有宿主行为。 |
| Carrier、Trait 与查询索引 | 已完成 | `43649f9`：CarrierManager.cs、CarrierIndex.cs、CarrierGroupIndex.cs 的现行实现。 |
| Identity 与持久化边界 | 已完成 | `43649f9`：IdRegistry、TypedAllocator 与 CarrierTraitSerializationTests；重复注册差异另见 IS001。 |
| Tag 与扩展 | 已完成 | `43649f9`：CarrierTagService 与 GAS 的覆盖路径。 |

## 范围

- NF.Core → 架构与消息
- NF.Core → Carrier、Trait 与索引
- NF.Core → Identity 与 Tag

## 架构与状态归属

`Architecture` 是应用实例的组合与生命周期边界；`ArchitectureFactory` 创建并登记实例，调用方通过工厂销毁由它创建的实例。容器按注册类型解析 Model、Service、Utility；Command 表达操作，Query 表达读取，类型事件在所属架构内发布。不要用静态字段在架构间共享可变业务状态。

| 状态范围 | 放在哪里 | 为什么 |
|---|---|---|
| 一个架构内一份共享业务状态 | Model | 给同架构内的服务和查询提供单一事实来源。 |
| 每个实体或业务实例各一份状态 | Carrier + Trait | 生命周期跟随实例，可按类型挂载、查询和序列化。 |
| 操作、流程与外部适配 | Service / Utility | 不因需要操作实例数据而再维护一份实例状态；Model 与 Trait 可同时使用。 |

初始化时先建立内建依赖，然后运行 `OnInit` 注册应用组件，初始化组件，再运行 `OnInitialized`，最后通知 `ArchitectureAfterInitEvent`。需要在关闭前收尾时使用 `ArchitectureBeforeShutdownEvent`：现行关闭路径在发布 After 事件前已经清空监听器。暂停/恢复是架构状态和钩子，不是对所有外部系统的通用暂停保证。

## Carrier、Trait 与查询索引

Carrier 以所属架构内的 `int` 句柄访问，`0` 不表示有效实例。同一数值不跨架构比较。Trait 按类型精确挂载；一对一 `CarrierIndex<TValue>`、分组 `CarrierGroupIndex<TKey>` 等索引服务于反查，不应另作业务状态真源。注册到 CarrierManager 的索引随 Carrier 销毁清理；调用方管理的外部资源仍由其所有者释放。选择索引前先区分常用点查和批量扫描，历史数据不构成每帧预算保证。

## Identity 与持久化边界

[Identity 需求 R011](../requirements/R011-identity-system.md)解释了持久化键与运行时句柄分离的目标。每个架构持有自己的 `IdRegistry`；`KeyIndex` 维护域内的键与 ID 映射，`IdAllocator` 发放运行期句柄，`TypedAllocator` 给分配的实例记录由调用方提供的类型 ID。已释放的数字句柄可能被重用，不能据此判断是否仍是原来的对象；业务存档不以裸运行时 ID 为跨架构依据。现行 `IdKey` 的命名空间分隔是冒号（如 `core:player`），不要拿点层级 Tag 字符串替代它。

载体恢复先重建载体，再恢复 Trait；需要在 Trait 里保留注册表引用时，由 `IIdRefTrait` 捕获并回填，保存 `domain + key` 而非旧数字 ID。目标架构必须先登记相应的域和键；恢复只查找，不会自动注册，找不到时记录告警并回填 `0`。只含旧 `carrierId` 的存档不是承诺支持的格式。类型发现与构造在裁剪/IL2CPP 下仍需要单独验证。

## Tag 与扩展

Core 默认使用 `CarrierTagService`，点分层规则由 `TagKey` 定义，索引位于 `core.tag` 域。Tag 归属与载体生命周期相关，但由独立服务管理。GAS 覆盖 Tag 服务，将挂载关系放入 ECS，并使用独立域；不能用 Core slot 代替 GAS 表 Code。见 [GAS 运行时设计](D011-gas-runtime.md)。

源码导航见 [Core 组件入口](../implementations/I001-current-source-entrypoints.md#core)。历史性能和载体问题的证据入口见[项目测试](../tests/T005-project-verification.md#历史证据)。
