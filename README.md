# NexusFramework

最后编辑版本：2.1.2

面向 Unity 的模块化框架：**Core** 提供架构、消息、Carrier / Trait、Identity、Tag 与托管序列化；**ECS** 提供批次写入和快照读取（预览）；**GAS** 提供技能、效果、属性与表现管线。

- **在自己的 Unity 项目中使用 NF：** 从[开发者手册](docs/guide-index.md)开始。按已发布 Git 标签或当前源码选择安装组合，再运行最小示例；不要混用两套 GAS API。
- [开发索引](docs/development-index.md)：设计、源码入口、验证证据及规划边界。
- [想法列表](docs/brainstorm-index.md)：讨论结论及未决项。

**2.1.2 补丁包含不兼容的底层重构。** Core 可单装；GAS `2.1.2` 须搭配 Core `2.1.2` 和 ECS `0.1.0-pre.1`。详见[安装与迁移指南](docs/guides/G001-install-and-release.md)。

UPM 包：[Core](Assets/NexusFramework/README.md) · [ECS](Assets/NexusFramework.ECS/README.md) · [GAS](Assets/NexusFramework.GAS/README.md)。开发文档按[总则](docs/documentation-standard.md)和[编写规范](docs/documentation-writing-standard.md)维护。

