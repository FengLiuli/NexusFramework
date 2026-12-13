# 想法列表

最后编辑版本：未发布

从讨论追溯设计取舍，按功能库查实现见[开发索引](development-index.md)。讨论结论不等同于已发布能力。

| 讨论 | 核心问题 | 后续文档 |
|---|---|---|
| [B001 内容包模型与交付边界](brainstorms/B001-content-pack-model.md) | 内容包如何组合数据、文本和资源？宿主编排与 SDK 各负责什么？ | [候选 R008](brainstorms/B001-content-pack-model.md#候选-r008本地编排与最小-sdk) · [ContentPacks 与 SDK](development-index.md#nfcontentpacks) · [本地化与宽表](development-index.md#本地化与宽表) |
| [B002 配置与物品的职责边界](brainstorms/B002-config-and-item-boundaries.md) | 多来源定义如何合并？物品实例和容器状态由谁维护？ | [R006 配置](requirements/R006-data-pack-config.md) · [R007 物品](requirements/R007-item-storage.md) · [D014 职责划分](designs/D014-data-pack-and-item-storage.md) |
| [B003 Carrier 内核与 ECS 扩展的拆分](brainstorms/B003-carrier-kernel-and-ecs-extension.md) | Core 装配与 ECS 后端如何拆分并独立验收？ | [R012 服务装配](requirements/R012-core-service-composition.md) · [R013 ECS 扩展](requirements/R013-ecs-carrier-extension.md) · [D016 快照](designs/D016-ecs-carrier-snapshot.md) |
| [B004 架构生命周期统一处理延迟关闭](brainstorms/B004-architecture-deferred-shutdown.md) | 如何在最外层执行结束后清理，并兼容外部宿主？ | [D017 延迟关闭](designs/D017-architecture-deferred-shutdown.md) · [P004 验收边界](plans/P004-known-issues-closure.md) |

早期讨论原文见 [Core 2.0.0 快照](https://github.com/FengLiuli/NexusFramework/tree/core-v2.0.0/docs/brainstorms)。
