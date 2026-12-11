# T019 Core 延迟关闭首切验收

最后编辑版本：未发布

对应 [D017](../designs/D017-architecture-deferred-shutdown.md)、[I016](../implementations/I016-core-deferred-shutdown.md)。旧实现基线见 [T018](T018-core-deferred-shutdown-probe.md)。

## 环境与结果

2026-12-11，Windows，Unity `2022.3.62f2c1`，EditMode，分支 `feat/ecs-carrier-foundation`。通过 Unity Pipeline 重新编译、异步启动测试并读取 `test_status` 终态。

| 选择范围 | 实测结果 |
|---|---|
| `DeferredShutdownProbeTests` | 首次专项 9/9 通过；最终程序集运行包含 10 项专项，均通过。 |
| `NexusFramework.Tests` | 首轮 528/529；修正后 529/529；加入审查修正及读档用例后，最终 530/530 通过，0 跳过。 |
| `NexusFramework.ECS.Tests` | 43/43 通过，0 跳过。 |
| `NexusFramework.Config.Tests` | 40/40 通过，0 跳过。 |

首轮完整回归的 `LifecycleCallbacks_CannotReenterTransitions` 失败：内部 `ArchitectureBeforeInitEvent` 经业务通知作用域派发，监听者调用同步 `Shutdown()` 时抛出异常，改变了初始化过渡原先的重入行为。修正为内部生命周期事件由过渡路径直接派发后，重编译及完整程序集复测通过；没有修改该旧测试。

读档审查修正后，新增用例确认 Trait 恢复回调中的关闭请求被延迟，已受理的读档仍能恢复存档 Tag，同时拒绝回调直接创建新载体。最终三套程序集均复测通过。

## 专项通过标准

| 路径 | 已核验行为 |
|---|---|
| 两项载体销毁（直接／外层显式保护） | 首项回调请求关闭尚未完成；回调再提交被拒绝；第二项仍成功派发，两项 ID 在 `OnShutdown()` 前均已回收；只关闭一次。 |
| 同批两项添加 Tag 与销毁 | 首项回调请求关闭后，新的公开 Tag 写入、销毁被拒绝；第二项 Tag 通知仍可读，既有销毁正常完成。 |
| Query → Command → Event（直接／外层显式保护） | 通知中的请求排队，命令先返回；查询抛出原异常，外层退出后清理。 |
| 独立业务事件 | 允许暂停；关闭后拒绝新的命令、查询和业务事件；其他现有监听者先于关闭运行。 |
| 暂停、恢复过渡 | 前置通知可排队；过渡钩子执行期间仍未完成，即使钩子抛异常也在过渡退出时完成，不等下一帧。 |
| 查询与清理同时出错 | 执行期间拒绝暂停；查询传出原异常，清理错误通过关闭请求单独报告。 |

本轮不验证 PlayMode、Player、自定义宿主与替代 Tag 后端，也不代表 ECS／Config 已迁移到新边界或可移除旧协调接口。
