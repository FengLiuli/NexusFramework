# T021 ECS 延迟关闭接入验收

最后编辑版本：未发布

对应 [D017](../designs/D017-architecture-deferred-shutdown.md)、[I020](../implementations/I020-ecs-deferred-shutdown.md)。迁移前对照见 [T020](T020-ecs-deferred-shutdown-probe.md)。

## 环境与结果

2026-12-11，Windows，Unity `2022.3.62f2c1`，EditMode。使用 Unity Pipeline 完成重编译，再按程序集异步运行测试并核对终态。首次编译因 `Architecture` 同名属性遮蔽类型模式失败；限定类型名后重新编译，通过后重新发起回归。首轮 ECS 47/47 通过；审查修正后复跑下列程序集：

| 程序集 | 最终结果 |
|---|---:|
| `NexusFramework.ECS.Tests` | 49/49 |
| `NexusFramework.Tests` | 533/533 |
| `NexusFramework.Config.Tests` | 40/40 |

共 622 项通过，0 失败、0 跳过。

## 验收覆盖

- 首个回执请求关闭后拒绝新提交；后续回执、载体 Tag 事件和扩展通知继续派发，监听者能够读取已发布快照。公共 `SendEvent` 仍不能替代帧内派发。未发布工作随后取消，World 只清理一次，不再开帧。
- 每次帧事件派发固定当次监听列表；监听者退订或抛异常不会截断同次剩余回调，下一次派发使用更新后的列表。
- 扩展发布抛异常：已有关闭请求时退出范围后按原顺序清理；无关闭请求时保留已发布快照和回执，结算未发布工作并拒绝继续推进，原异常照常传出。
- 显式重实现旧协调接口的派生宿主仍接收原协调派发。既有用例复验了暂停、执行期取消、初始化回滚与 World 清理顺序。

未运行 PlayMode、Player 或独立 UPM 安装验证，未单独搭建不继承 `Architecture` 的自定义宿主。本轮不验证 Config 的迁移、不移除旧接口、不发布包。
