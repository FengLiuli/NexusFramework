# I017 Core 关闭完成通知

最后编辑版本：未发布

对应 [IS001](../issues/IS001-core.md#关闭后的事件监听) 与 [D017](../designs/D017-architecture-deferred-shutdown.md)。

正常关闭时，组件反初始化并解绑后，架构保留 `ArchitectureAfterShutdownEvent` 仍有效的订阅快照。原事件表、域权限及组件容器按原序清理成功后，状态进入 `Shutdown`，再逆序派发快照，逐个隔离监听者异常。回调期间的事件注册在退出时清空，关闭过渡保护仍有效；工厂在通知返回后才移除实例并回收 ID。

清理失败、初始化回滚、未初始化直接关闭和重复关闭不发 After。依赖组件的收尾仍应放在 Before。

专项和回归结果见 [T020](../tests/T020-core-is001.md)。