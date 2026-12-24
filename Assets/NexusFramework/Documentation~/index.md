# NexusFramework Core 3.0.0-pre.2

[安装与升级](../README.md#安装) · [变更记录](../CHANGELOG.md) · [Core 的 UPM 片段](https://github.com/FengLiuli/NexusFramework/blob/core-v3.0.0-pre.2/Release/ai-v0.1.0-pre.1/upm/core.json)

从 [README](../README.md) 的架构示例开始，确认调用方能注册并取得服务，再接入数据载体、事件和标识服务。单用 Core 仅需 Unity 内置 JSON 模块。接入 AI 时同时使用 ECS `0.3.0-pre.2` 与 AI `0.1.0-pre.1`。

## 可选的用法知识

交付包提供 [Core 知识文件](Atlas/core.atlas.json)。运行时无需 NexusAtlas。需要导入知识时，按 `Release/ai-v0.1.0-pre.1/manifest.json` 核对组件、版本及摘要，预览同目录下的 `atlas/core.json`。已按 AI 计划安装三包知识的工程无需重复导入 Core。
