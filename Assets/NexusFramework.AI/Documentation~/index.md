# NexusFramework AI 0.1.0-pre.1

[安装三包](../README.md#从空工程接入) · [运行示例](../README.md#运行-quick-start) · [示例源码](../Samples~/QuickStart/QuickStart.cs) · [更新与回退](../README.md#更新与回退) · [变更记录](../CHANGELOG.md)

## 第一次接入

1. 使用 Unity 2022.3 和配套的 Core `3.0.0-pre.2`、ECS `0.3.0-pre.2`、AI `0.1.0-pre.1`。使用已发布标签时合入 [Git UPM 三包片段](https://github.com/FengLiuli/NexusFramework/blob/ai-v0.1.0-pre.1/Release/ai-v0.1.0-pre.1/upm/ai.json)。在本地源码目录可用 `python -I Tools/generate-upm-manifest.py ai`。旧 All 不含 AI，旧 ECS `0.3.0-pre.1` 缺少缓冲接口。
2. 导入 **Quick Start**，在 Unity 主线程调用 `NexusFramework.AI.Samples.QuickStart.Run()`。验证最后一份快照中操作 42 的效用为 80，意图序号为 1，反馈为 `Succeeded`，余额为 0。示例由宿主模拟执行结果。
3. 在[自己的架构](../README.md#在已有架构中接入)中，首次开帧前创建 `AIService`，只对需要决策的载体显式挂载。宿主报告记忆、提供公式并决定何时执行。AI 不会主动移动角色或调用技能。

## 排查

- [为何没有撤退](../README.md#为什么没有撤退) 给出从候选资格到反馈的查询路径。
- [分组与相容改变](../README.md#分组与相容改变) 说明多项拉取、重复支持和冲突处理。每个消费者独立保存游标。
- [故障和收尾](../README.md#故障和收尾) 说明回调失败、快照发布和重建。只在成功开帧后消费新意图。

## 可选的用法知识

运行时无需 NexusAtlas。交付包中的 [AI 知识文件](Atlas/ai.atlas.json) 与 Core、ECS 的知识文件互相配套。使用 NexusAtlas 时，扫描实际包目录，按 `Release/ai-v0.1.0-pre.1/manifest.json` 核对三包组件、版本、源码修订和摘要。

预览同目录下的 `atlas/ai.json`。若使用 Unity 缓存中的文件，在计划副本中仅调整 `file` 路径，保留原摘要和安装目标。确认没有未处理的依赖或本地编辑冲突后再安装。版本回退时按安装历史预览对应的知识回退。
