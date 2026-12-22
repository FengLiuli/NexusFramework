# NexusFramework

面向 Unity 的模块化框架。Core 提供会话、消息、对象数据与表现绑定。ECS 发布批次快照，GAS 处理技能与效果。Config 合并配置，Inventory 管理物品。Asset、Localization 和 Presentation 可分别接入，Content 管理本地内容的启动与关停。

查看 [3.0 预发布安装说明](Release/README.md)和[升级步骤](Assets/NexusFramework.All/README.md#从旧版升级)。

## 打开本仓库

使用 [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt) 指定的 Unity 版本打开仓库根目录。框架已在 Assets 中。编译后选择 [Emberheart 战斗示例](Assets/Demo/Scenes/EmberheartDemo.unity) 或 [配置与内容示例](Assets/ConfigDemo/ConfigDemo.unity)。默认构建列表只启用 [Demo](Assets/Scenes/Demo.unity)。

## 在其他 Unity 工程安装

在 Package Manager 中选择 **Add package from git URL**，单装 Core 时输入下列地址。

```text
https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework#core-v3.0.0-pre.1
```

其他组合请从 [Release/upm](Release/upm) 选择依赖片段，例如 [Inventory](Release/upm/inventory.json)、[Inventory 与 GAS](Release/upm/inventory-gas.json) 和 [All](Release/upm/all.json)。合入宿主依赖并核对锁文件。每个组件自带 `Documentation~/Atlas` 用法知识，由 NexusAtlas 接入和更新。

## 用一瓶药水选择模块

| 目标 | 清单参数 | 权威写入与可见时点 |
|---|---|---|
| 只读图鉴 | `config` | 各来源合表成功后通过只读表查询 |
| 背包独立使用 | `inventory` | 库存服务接受 Use 后立即读取该实例 |
| 消耗需战斗确认 | `inventory gas` | 先预留，再提交效果。下一次成功开帧检查回执并确认消耗或释放预留 |
| 叠加语言、内容和音效 | `all` | 译文和资源路径随语言更新。表现监听已发布的属性变化 |

见[药水接入与迁移](Assets/InventoryDemo/README.md)。按模块查阅 [Core](Assets/NexusFramework/README.md)、[ECS](Assets/NexusFramework.ECS/README.md)、[GAS](Assets/NexusFramework.GAS/README.md)、[Config](Assets/NexusFramework.Config/README.md) 和 [Content](Assets/NexusFramework.Content/README.md)。
