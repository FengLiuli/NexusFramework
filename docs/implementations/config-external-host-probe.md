# Config 外部宿主兼容性探针实现

最后编辑版本：未发布。对应 [D017](../designs/D017-architecture-deferred-shutdown.md) 与 [I021](I021-config-deferred-shutdown.md)。工作树基于 `bffd2b91df0aa3e2b8003d8343d39d86bcbc23ec`。

改动共 2 个文件：新增本记录，修改独立测试程序集的 [TableModelTests.cs](../../Assets/Tests/ConfigDataPacks/TableModelTests.cs)，无删除；独立验收记录不计入。无生产代码或契约改动。

- `ExternalHost` 直接实现 `IArchitecture`，只装配一个 `TableModel`，自行负责初始化、清理和解绑。不继承 `Architecture`，不提供协调器。
- `CoordinatedExternalHost` 在相同装配上实现旧协调接口的 Config 所需成员。宿主持有执行深度、关闭意图和待完成请求；最外层保护退出时执行关闭并完成请求。未用到的接口成员明确不支持。夹具不是生产宿主实现，也不模拟工厂、通知、暂停或 ECS。
- 两种宿主共用真实 `TableModel.RegisterDataPack`。无协调器走原有直接登记路径；协调宿主从 `ProtectExecution()` 进入，登记整包并复位重入标记后才释放保护。夹具在回调、清理前及关闭完成时观察真实表视图，而不是模拟 Config 的表结算。
