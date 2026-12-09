# IS001 Core 已知问题与待核对偏差

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [关闭后的事件监听](#关闭后的事件监听) | 未开始 | `43649f9`，静态确认清理顺序；尚未修复。 |
| [重复注册的来源判定](#重复注册的来源判定) | 未开始 | `43649f9`，源码与旧需求分歧，契约待裁决。 |
| [载体销毁的索引快照分配](#载体销毁的索引快照分配) | 未开始 | `43649f9` 静态可见分配，历史测量不当作本轮复测。 |

## 范围

- NF.Core → 架构与消息 → Architecture
- NF.Core → Identity 与 Tag → KeyIndex
- NF.Core → Carrier、Trait 与索引 → CarrierManager

## 关闭后的事件监听

[Architecture.Shutdown](../../Assets/NexusFramework/FrameworkArchitecture.cs#L245) 清空监听器后才发送 `ArchitectureAfterShutdownEvent`，现有订阅者不会收到通知。需要收尾时监听 `ArchitectureBeforeShutdownEvent`，不要依赖 After 回调。

## 重复注册的来源判定

[KeyIndex.TryRegister](../../Assets/NexusFramework/Identity/KeyIndex.cs#L102) 同键同 ID 幂等成功，冲突不覆盖，但没有旧需求 RID14 所说的来源判别和告警。详见 [R011](../requirements/R011-identity-system.md#重复注册待裁决)。在契约确认前，要求按来源拒绝重复的宿主不要依赖此 API 代做判定。

## 载体销毁的索引快照分配

[BaseCarrierService](../../Assets/NexusFramework/Service/BaseCarrierService.cs) 的 `DestroyCarrier` 仍复制已注册索引列表，高频销毁时会产生额外分配。期望如需优化则降低分配，同时保持销毁与索引回调语义。实际影响随索引数与调用频率变化，参见 [11 月 19 日基准记录](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-19-identity-review-fixes.md)；本轮没有重新测量。其他待复核的性能建议见[历史 backlog](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-17-carrier-issues-backlog.md)，未将其逐条认定为现行缺陷。
