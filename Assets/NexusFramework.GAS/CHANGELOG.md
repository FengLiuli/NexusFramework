# Changelog

最后编辑版本：2.2.0

本文件记录 `com.nexusframework.gas` 的版本变更。版本号规则见
[D013](https://github.com/FengLiuli/NexusFramework/blob/main/docs/designs/D013-package-release.md)。

## 2.2.0

- 增加可选 Config 适配、JSON 组合加载和宿主 Cue 隔离，配套 Core 2.2.0 与 ECS 0.2.0-pre.1。

## [2.1.2] - 2026-12-09

**2.1 系列补丁，不保证 API 兼容。** 升级前查阅[安装与迁移指南](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.2/docs/guides/G001-install-and-release.md#升级项目)。

- 战斗执行迁移到独立 ECS 包，改为宿主驱动帧、提交请求及发布后读取。
- 新增按标签驱散效果；依赖 Core `2.1.2` 与 ECS `0.1.0-pre.1`。

## [2.1.0] - 2026-12-04

**包含破坏性 API 变更，须搭配 Core 2.1.0。** 自定义 GAS 架构需将组件注册移至 `RegisterComponents()`，通过 `GetService<ITagService>()` 获取标签服务。

- GAS 改用普通服务装配，保留现有 ECS World、Tag 配置 Code 和 ASC 战斗数据路径。
- 无效载体类型不会留下实体；已绑定 ASC 必须经 `DestroyGASCarrier()` 销毁，不支持通用 Carrier 销毁绕过该入口。
- 本版不改 ASC 附属实体级联清理、World 与 Timer 的初始化顺序依赖，也不迁移到 ECS 快照后端。

## [2.0.0] - 2026-11-21

首个正式版本。此前没有已发布版本，因此不存在从旧版本迁移的路径。

### Added

- 基于 NexusFramework Core 2.0.0 的 ECS 驱动 Gameplay Ability System。
- 属性（Attribute）、效果（Effect）、能力（Ability）、标签（Tag）、Cue、MMC 的运行时与配置加载链路。

### Changed

- `GASEntityMapModel` 改用 Core 的 Carrier 索引查询。
- Tag 服务适配 Core 的独立 Tag 运行时（`ITagService`）。
- `com.unity.burst` 依赖固定为 1.8.19。
- `package.json` 新增对 `com.nexusframework.core` 的依赖声明。

### Fixed

- 修复 GAS 数据流与 Tag 同步中的状态不一致问题。
