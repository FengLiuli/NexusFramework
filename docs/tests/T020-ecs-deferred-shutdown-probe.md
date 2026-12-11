# T020 ECS 延迟关闭接入验证

最后编辑版本：未发布

对应 [D017](../designs/D017-architecture-deferred-shutdown.md) 与 [I018](../implementations/I018-ecs-deferred-shutdown-probe.md)。这是现有机制的对照验证，不是迁移后验收。

## 环境与结果

2026-12-11，Windows，Unity `2022.3.62f2c1`。通过 Unity Pipeline 重新编译，使用 `run_tests --mode editor --filter_type assembly --filter NexusFramework.ECS.Tests --async_tests true` 启动，再以 `test_status` 核对终态：**45/45 通过，0 失败、0 跳过**，含新增的两项对照。

## 对照观察

| 阶段 | 实测 |
|---|---|
| 首个回执请求关闭 | 请求仍在排队，新提交立即被拒绝。 |
| 剩余发布 | 第二个回执、载体 Tag 事件与扩展发布依次继续。Tag 监听可读取本次已发布的快照，扩展运行时 World 仍存活。 |
| 扩展通知 | 仅替换扩展事件的发送入口时，`SendProtectedEvent` 能送达已受理的通知；公共 `SendEvent` 将其挡在关闭门禁之外。此差异是对照的预期，并非 ECS 现行故障。 |
| 清理 | 未发布工作在扩展发布后取消，取消回调期间 World 仍存活；随后 World 被释放、只关闭一次，`TryBeginFrame()` 不再打开新帧。 |

程序集现有用例也复验了通知内暂停、执行期关闭取消、发布故障以及启动失败的 World 清理。本轮未修改生产代码，未验证 PlayMode、Player，亦未验证移除旧接口后的跨程序集形态。

## 接入结论

可复用现有 `Architecture` 的关闭排空机制，不应将 ECS 整帧发布包成业务命令，也不能将已受理通知换成公共 `SendEvent`。迁移须保留由运行时拥有的整批通知边界、通知期间的暂停语义和关闭门禁后的定向派发；受控接入的具体形态待实现时验证。
