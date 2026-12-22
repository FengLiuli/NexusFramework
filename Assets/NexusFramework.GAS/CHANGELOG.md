# Changelog

## [3.0.0-pre.1]

随 UPM 包交付对应版本的 Atlas 用法知识，入口见 `Documentation~/index.md`。

战斗执行层迁入本包的 `NexusFramework.GAS.Execution` 程序集，粒子模块依赖随之迁入。配套 Core `3.0.0-pre.1` 和 ECS `0.3.0-pre.1`。在 `OnInit` 完成战斗定义登记。表桥仍可选，预设入口需要配套 Config。

效果的即时、持续子组都加入后再排序。手动战斗 World 只建立实际推进的战斗组，独立 World 的公开安装入口在固定步前回放帧首命令缓冲。升级时检查自定义系统是否从手动 World 获取过未被推进的标准组。

早期候选：2.2.1（未发布）

本文件记录 `com.nexusframework.gas` 的版本变更。版本号规则见
[D013](https://github.com/FengLiuli/NexusFramework/blob/main/docs/designs/D013-package-release.md)。

## 2.2.1（候选，未发布）

- 修正 JSON 禁用标签反转，与配套 ECS 一起修正技能互斥、打断、临时标签回收及宿主退出后的表现解绑。
- 拒绝未知 ASC、缺失配置引用和不完整的技能逻辑；启动后不能补装标签层级或属性集定义。已入队请求使用提交时的配置副本。
- 生产宿主按 `BattleTypes` 解析技能、任务、Cue、MMC 和目标捕获器。升级时请迁移依赖静态注册的 JSON/Luban 加载代码；无参加载器仍供旧工具使用。
- 精确依赖 Core `2.2.0` 和 ECS `0.2.0-pre.2`。内置 Cue 的共用音源干扰、Prefab 跟随挂载与粒子根回收问题不在本补丁修复范围；GitHub HTTPS 安装和 IL2CPP 尚无通过证据。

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
