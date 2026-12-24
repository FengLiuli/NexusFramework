# Changelog

## [0.3.0-pre.2]

- 增加 `ECSCarrierService.RegisterBufferTrait` 和 `ECSSystemFrame` 的 `GetBufferCarrierIds`、`TryReadBuffer`、`TryWriteBuffer`。载体显式挂载缓冲，回调内读写副本，外部在下一次成功开帧读取投影。
- 配套 Core `3.0.0-pre.2`，更新随包知识和[接入说明](README.md)。回退到旧版前先撤下依赖缓冲接口的调用。

## [0.3.0-pre.1]

随 UPM 包交付对应版本的 Atlas 用法知识，入口见 `Documentation~/index.md`。

只使用载体与快照的工程仍可独装 ECS 和 Core。战斗类型改由 GAS 提供，直接引用者需增加 `NexusFramework.GAS.Execution`。升级到 Core `3.0.0-pre.1` 后，核对项目系统次序和下一次成功开帧时的快照。

## 0.2.0-pre.2（候选，未发布）

- 战斗运行时使用当前 World 的标签上下文判断技能互斥与打断，按来源清理技能结束或取消时授予的标签。
- 关闭战斗 World 时先执行持续 Cue 的终止回调，再解绑仍存活的表现对象。
- 增加宿主级战斗类型配对目录，校验角色和技能装配，并复制已提交的战斗定义，避免外部修改影响已入队请求。
- 仍精确依赖 Core `2.2.0`；与 GAS `2.2.1` 配套。

## 0.2.0-pre.1

- 支持稳定引用恢复、外部宿主及战斗条件修复，配套 Core 2.2.0。

## 0.1.0-pre.1

- 从 GAS 分离 ECS 运行时，提供 Carrier 批次、回执和快照。
- 预览版 `ecs-v0.1.0-pre.1` 精确依赖 Core `2.1.2`。
