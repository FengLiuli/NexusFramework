# NexusFramework 开发者手册

最后编辑版本：2.2.0

本手册写给**在自己的 Unity 项目中依赖 NF 的开发者**。从安装、跑通第一条业务流程，到选择 API、组合功能和排查失败，都以宿主项目需要做的事为主。仓库的 Demo 和测试可用作参考，但不随 UPM 子包安装。

## 先选你安装的版本

| 我正在做什么 | 接入路线 |
|---|---|
| 新项目采用已发布的 Git 包 | [G001 固定发布标签](guides/G001-install-and-release.md#install) ：Core 单装用 `core-v2.2.0`；GAS `2.2.0` 另需 Core `2.2.0` 与 ECS `0.2.0-pre.1`；旧版见 [G006](guides/G006-released-packages.md)。 |
| 跟随源码，只用架构、消息、通用数据和存档 | [G001 本地安装](guides/G001-install-and-release.md#本地开发包) → [G002 Core](guides/G002-core-quickstart.md)。 |
| 跟随源码，用 Unity Entities 实现通用对象和帧快照 | [G001 本地安装](guides/G001-install-and-release.md#本地开发包) → [G002 Core](guides/G002-core-quickstart.md) → [G005 ECS](guides/G005-ecs-snapshot.md)。不必安装 GAS。 |
| 跟随源码，开发技能、战斗与表现 | [G001 本地安装](guides/G001-install-and-release.md#本地开发包) → [G003 GAS](guides/G003-gas-quickstart.md) → [G007 战斗配方](guides/G007-gas-recipes.md)。GAS 已装配 ECS，不要再建第二套帧驱动。 |
| 跟随源码，用 Excel 制作通用配置数据包 | [G008 独立 Config 接入](guides/G008-config-data-packs.md)：不依赖 GAS，支持已验证的 Resources 与 File 来源。 |
| 用表格维护 GAS 配置 | 对应版本的 GAS 主流程跑通后，进入 [G004 Luban](guides/G004-luban-workflow.md)。只用 C# 配置可以跳过。 |

**不要混用 API。** G002、G003、G005 和 G007 覆盖 2.2.0 的 Core、ECS 与 GAS 帧 API。目录中的版本号不等于 API 相同；遇到 `IIdService` / `IIDService` 或 `CreateGASCarrier` / `RequestCreateGASCarrier` 的差异，先查宿主的包来源和锁文件。

## 按功能查用法

| 功能 | 从哪里开始 | 使用者要掌握的边界 |
|---|---|---|
| 安装、程序集引用、升级、验证发布包 | [G001 安装与升级](guides/G001-install-and-release.md) · [G006 发布版](guides/G006-released-packages.md) | Git 标签与本地检出走不同路线；不要重复导入源码和 UPM 包。 |
| 业务架构、Model/Service/Utility、工厂和多个会话 | [G002 启动架构与组织业务](guides/G002-core-quickstart.md#启动架构与组织业务) | 先定所有者和初始化顺序，区分调用与实例的生命周期。 |
| Command / Query、事件、Unity UI 和局部绑定 | [G002 消息与绑定](guides/G002-core-quickstart.md#通过命令修改用查询读取用事件通知) | 同步命令不是事务；订阅随使用者解绑；局部绑定不是全局消息总线。 |
| Carrier / Trait、数值修饰、Tag 与反向索引 | [G002 托管载体](guides/G002-core-quickstart.md#用-carrier-和-trait-管理多实例状态) | 托管读取返回副本；数值需走修改入口；用专门索引维护业务关系。 |
| 稳定身份、域、独立分配器与托管存档 | [G002 Identity](guides/G002-core-quickstart.md#区分稳定键和运行时-id) · [存档](guides/G002-core-quickstart.md#保存与恢复托管载体) | 数字只在当前域和架构中有效，持久引用用稳定键，恢复后重建映射。 |
| 通用 ECS、快照、跨实体规则和来源 Tag | [G005 首帧](guides/G005-ecs-snapshot.md#first-frame) · [实例与规则](guides/G005-ecs-snapshot.md#instance-api) | ECS 只投影已登记的数值 Trait；普通规则与原子项的读写时点不同。 |
| 批次回执、冲突、暂停、关闭和故障 | [G002 实时批次](guides/G002-core-quickstart.md#选择实时或快照读写) · [G005 帧契约](guides/G005-ecs-snapshot.md#frame-contract) | `Queued` 不代表生效；成功回执也不替代业务结果；只在承诺的粒度内原子。 |
| GAS 战斗宿主、ASC、属性、初始与临时 Tag | [G003 接入自己的工程](guides/G003-gas-quickstart.md#接入自己的工程) · [属性与 UI](guides/G003-gas-quickstart.md#属性标签与-ui) | 固定步在宿主帧中推进；角色与 Carrier 共享身份；读取已发布的当前值。 |
| 技能、时间轴、目标捕获、消耗和冷却 | [G003 Ability](guides/G003-gas-quickstart.md#ability制作和触发技能) · [G007 时间轴配方](guides/G007-gas-recipes.md#timeline-recipe) | 激活回执不保证通过玩法判定；由任务真正扣费、命中和施加冷却。 |
| 即时/持续/周期效果、堆叠、标签判定和 MMC | [G003 Effect](guides/G003-gas-quickstart.md#effect修改数值或维持状态) · [G007 效果配方](guides/G007-gas-recipes.md#effect-recipes) | 区分基础值和当前值；先验证状态与数值，再接 Cue。 |
| Cue、战斗事件和表现生命周期 | [G003 Cue](guides/G003-gas-quickstart.md#cue播放表现) · [G007 视图配方](guides/G007-gas-recipes.md#presentation-recipe) | 以当前有接线的事件或快照更新 UI；表现不是玩法结果的依据。 |
| C# 扩展、Luban 表结构、导出、桥接及验证 | [G003 扩展钩子](guides/G003-gas-quickstart.md#扩展钩子) · [G004 表到 ASC](guides/G004-luban-workflow.md) | 配置类型不是运行时代码；表校验、Unity 桥接和实际战斗是不同检查。 |

## 不在当前交付范围内

NF 已提供搭建玩法的底层能力，不附带成品物品栏、运行时内容包加载/热更新、通用本地化系统、战斗 World 存档或命令撤销栈。不要把设计稿、默认返回值或 Editor 专用入口当作可用功能。各章标明已知限制和验证范围。看设计、规划、实现及既有测试请走[开发索引](development-index.md)，查未修复问题请看 [Core](issues/IS001-core.md)、[GAS](issues/IS002-gas.md) 和 [Luban](issues/IS003-luban.md)。
