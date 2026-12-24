# Changelog

## [3.0.0-pre.2]

更新随包 Atlas 用法知识、安装说明和版本信息，供 ECS `0.3.0-pre.2` 与 AI `0.1.0-pre.1` 配套使用。运行时代码和公开 API 与 `3.0.0-pre.1` 一致。单独安装、升级和回退见 [README](README.md)。

## [3.0.0-pre.1]

随 UPM 包交付对应版本的 Atlas 用法知识，入口见 `Documentation~/index.md`。

扩展载体数值、字段引用和 Cue 契约。迁移时保留旧档，逐项核对自定义 Trait 引用的域、稳定键和读回值。预览组合中的其余九包都精确依赖本版 Core。

上次发布版本：2.2.0

本文件记录 `com.nexusframework.core` 的版本变更。版本号规则见
[D013](https://github.com/FengLiuli/NexusFramework/blob/main/docs/designs/D013-package-release.md)。

## 2.2.0

- 增加分组索引缓冲查询和延迟关闭保护，完善外部宿主域授权。

## [2.1.2] - 2026-12-09

**2.1 系列补丁，不保证 API 兼容。** 升级前查阅[安装与迁移指南](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.2/docs/guides/G001-install-and-release.md#升级项目)。

- 载体按类型分域；更新服务装配、ID/MMC 契约及批次与快照入口。
- 保留 2.1.1 的载体恢复保护，并适配分域句柄回收。

## [2.1.1] - 2026-12-06

- 修复载体读档期间的句柄复用：若 Trait 回调销毁正在恢复的载体，读档返回 `0`，不将存档 Trait 或 Tag 挂到随后创建的载体。公开 API 与存档格式不变。

## [2.1.0] - 2026-12-04

**包含破坏性 API 变更。** 从 2.0.0 升级前，请阅读 [迁移说明](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/docs/implementations/I002-core-service-composition.md#api-迁移与-core-示例)。

- 新增 `RegisterComponents()`：显式注册 Core 服务，校验并冻结装配，组件初始化后才执行架构 `OnInit()`；不再支持同键覆盖或启动后注册组件。
- Carrier、Tag 和 ID 通过 `GetService<T>()` 访问；移除三种专用 getter、旧 Carrier 管理器契约和指定数字 ID 的创建重载。
- Trait 由 Carrier 服务创建和持有，重复挂载不覆盖；数值通过 MMC 修改。新增批次契约，默认托管服务仍实时生效；未交付生产 ECS 快照后端。
- 声明 Unity 内置 JSON 模块依赖，Core 不需要安装 GAS 或 Entities。

## [2.0.0] - 2026-11-21

首个正式版本。此前没有已发布版本，因此不存在从旧版本迁移的路径。

### Added

- Identity 子系统：命名空间化标识、KeyIndex、IdAllocator、TypedAllocator。
- Carrier 索引注册机制：`CarrierIndex`、`CarrierGroupIndex`、`TagRuntimeIndex`。
- `ArchitectureFactory` 架构 ID 分配器与 Carrier 命名空间隔离。
- 独立 Tag 运行时：`ITagService`、`CarrierTagService`。
- 过渡 API 基础设施：`TransitionalApiAttribute`。

### Changed

- 删除 `CarrierId`，Carrier 改用命名空间化字符串键标识。
- Tag 职责从 `CarrierManager` 剥离，改由 `ITagService` / `CarrierTagService` 承担。
- `CarrierManager` 内部结构与查询路径重构。
- `Framework` / `FrameworkArchitecture` 的服务注册与访问路径调整。

### Fixed

- 修复 Trait 反序列化顺序导致的状态丢失。
