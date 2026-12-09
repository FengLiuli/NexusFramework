# I005 面向依赖方的开发者手册

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 版本分流、功能导航与操作配方 | 已完成 | [开发者手册](../guide-index.md)：工作区与发布标签分别导航，补充共享冷却、效果到期、视图和表参数配方。 |

## 范围

- NF.Core → 架构与消息 → Architecture、ArchitectureFactory
- NF.Core → Carrier 与 Trait → BaseCarrierService
- NF.ECS → 批次执行与快照 → ECSRuntimeService
- NF.GAS → 技能、效果与发布 → GASArchitecture、BattleRuntime
- NF.GAS → 配置与代码生成 → LubanConfigLoaderGenerator、XParamFiller

## 实际改动

只修改文档，不改变包版本、公开 API、Demo、测试源码或游戏运行逻辑。入口按已发布包与当前工作区分流；现行手册按业务任务继续使用 G001–G005，G006 集中说明发布版入口和迁移，G007 为时间轴、堆叠到期及 UI 提供组合示例，并明确记录驱散配置的当前限制。工具指南明确区分生成器使用的短名与程序配置的注册键，说明类型、参数与表的转换链。

## NF 组件代码索引

- **Core：** [Core 装配入口](I003-core-service-composition-fix.md#架构与装配)记录 `Architecture` 的初始化和组件登记；[默认 Carrier 入口](I003-core-service-composition-fix.md#carriertrait-与批次)记录托管数据、批次和存档。
- **ECS：** [ECSRuntimeService.Frames.cs](../../Assets/NexusFramework.ECS/ECSRuntimeService.Frames.cs) · `TryBeginFrame` / `EndFrame` 是快照和回执可见性的帧边界。
- **GAS：** [GASArchitecture.cs](../../Assets/NexusFramework.GAS/GASArchitecture.cs) · `RequestCreateGASCarrier` / `RequestActivateAbility` 是工作区推荐的宿主入口；[BattleRuntime.cs](../../Assets/NexusFramework.ECS/Battle/BattleRuntime.cs) · `Install` / `Advance` / `Publish` 连接定步与发布事件。发布包仍以 [gas-v2.1.0 标签源码](https://github.com/FengLiuli/NexusFramework/tree/gas-v2.1.0/Assets/NexusFramework.GAS)为准。
- **配置：** [LubanConfigLoaderGenerator.cs](../../Assets/NexusFramework.GAS/Editor/CodeGen/LubanConfigLoaderGenerator.cs) · `WriteRegisterAllConfigToMethod` 输出表到模型的桥接；[XParamFiller.cs](../../Assets/NexusFramework.GAS/Config/XParamFiller.cs) · `Fill` 根据参数声明映射普通与多态字段。

## 遗留

历史标签不可原地改写；标签内以原有文档为准，不将预览功能回溯为旧版能力。完整 Player、表配置和独立宿主的交付状态不由这次指南调整改变。
