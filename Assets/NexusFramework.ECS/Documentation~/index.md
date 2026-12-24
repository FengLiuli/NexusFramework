# NexusFramework ECS 0.3.0-pre.2

[安装与升级](../README.md#安装与验证) · [项目缓冲](../README.md#为载体登记项目缓冲) · [变更记录](../CHANGELOG.md) · [ECS 的 UPM 片段](https://github.com/FengLiuli/NexusFramework/blob/ecs-v0.3.0-pre.2/Release/ai-v0.1.0-pre.1/upm/ecs.json)

使用 Core `3.0.0-pre.2`。在第一次成功开帧前注册项目系统和缓冲 Trait。挂载后在 `prepare` 或 `collect` 中读写数组副本，先由后序系统检查同批结果，再核对下一次成功开帧时的外部快照。回退到 `0.3.0-pre.1` 时须先移除对这些缓冲接口的调用。

## 可选的用法知识

交付包提供 [ECS 知识文件](Atlas/ecs.atlas.json)。运行时无需 NexusAtlas。需要导入知识时，按 `Release/ai-v0.1.0-pre.1/manifest.json` 核对 Core 与 ECS 的组件、版本及摘要，预览同目录下的 `atlas/ecs.json`。接入 AI 时可直接使用 `atlas/ai.json`。
