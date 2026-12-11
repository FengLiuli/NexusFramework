# IS001 Core 已知问题与待核对偏差

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [关闭后的事件监听](#关闭后的事件监听) | 已修复 | [I017](../implementations/I017-core-after-shutdown.md)；[T020 EditMode](../tests/T020-core-is001.md#editmode-回归)通过。 |
| [重复注册的来源判定](#重复注册的来源判定) | 已裁决 | 保留映射幂等，不改 API；见 [R011](../requirements/R011-identity-system.md#重复注册契约) 与 [I019](../implementations/I019-key-index-registration-contract.md)。 |
| [载体销毁的索引快照分配](#载体销毁的索引快照分配) | 已优化 | [I018](../implementations/I018-carrier-destroy-index-snapshot.md)；[T020 复测](../tests/T020-core-is001.md#销毁分配)确认稳定注册表下消除每次销毁的快照分配。 |

## 范围

- NF.Core → 架构与消息 → Architecture
- NF.Core → Identity 与 Tag → KeyIndex
- NF.Core → Carrier、Trait 与索引 → BaseCarrierService

## 关闭后的事件监听

旧实现清空全部订阅后才尝试派发 `ArchitectureAfterShutdownEvent`。现行正常关闭成功后向清理时仍有效的订阅派发 After；组件已解绑，依赖组件的收尾应继续使用 `ArchitectureBeforeShutdownEvent`。清理失败、初始化回滚、未初始化直接关闭均不发 After。

## 重复注册的来源判定

[KeyIndex.TryRegister](../../Assets/NexusFramework/Identity/KeyIndex.cs#L102) 同键同 ID 幂等成功，冲突拒绝且不覆盖。历史 RID14 的来源判重和告警不再由低层映射承担；需要该行为的加载器应在提交映射前处理。详见 [R011](../requirements/R011-identity-system.md#重复注册契约)。

## 载体销毁的索引快照分配

[BaseCarrierService](../../Assets/NexusFramework/Service/BaseCarrierService.cs) 只在索引注册表变更后的首次销毁重建快照；索引回调仍在锁外执行。Unity Editor 稳态测量中，有 1 或 8 个索引时每次销毁少一次托管分配，0 索引组不变。不是销毁整体零分配，也未复测其他[历史性能事项](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/progress/2026-11-17-carrier-issues-backlog.md)。
