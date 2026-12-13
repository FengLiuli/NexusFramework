# R004 由配置创建 GAS ASC

## 内容清单

最后编辑版本：2.0.0

| 内容 | 状态 | 依据 |
|---|---|---|
| ASC 配置与缺失项行为 | 已完成 | `43649f9`：对照 ConfigModel 与 GASArchitecture 的创建重载；确认运行时契约。 |
| 真实 Luban 表验收 | 已完成 | `TableAscGrantsMovementAndPublishesConfiguredState` 验证 ASC 0 的等级、标签、HP 初值 100 与上下限、1001 定点移动、1002 位移、1003 旋转及未知 ASC 降级。 |

2026-12-12，Unity 2022.3.62f2c1 EditMode 联验：`EmberheartDemoRegressionTests` 7/7、`ProductionGASRegressionTests` 47/47、`GasConfigOfficialTests` 10/10。`Logs/is004-movement.xml` 共 64/64 通过，跳过 0，退出码 0。

## 范围

- NF.GAS → 配置与代码生成
- NF.GAS → Carrier、Tag 与桥接

## 目标与边界

宿主按 ASC 配置创建架构内 Carrier 和 ECS Entity，并从配置写入等级、固定 Tag、属性集和初始能力。调用者接收架构内的 `int` 句柄，而不是旧版 `CarrierId` 类型。GAS 创建入口只依赖运行时配置模型，不直接读取 Luban 表或 JSON；默认 JSON loader 对 ASC/属性集查询不提供实现。接入方式见 [D012](../designs/D012-luban-integration.md)。

## 真实表接入记录

`Logs/is004-updated.xml` 中失败的是 `RequestActivateAbility(actor, 1001)`，不是 ASC 创建。`cfg.vector3` 的字段是 `X/Y/Z`，`XParamFiller.ReadFloat` 原先按小写精确查找，导致 `ALMoveTo` 参数填充失败。加载器返回空能力配置，角色未获得 1001，激活时找不到对应能力，回执为 `ValidationFailed`。向量读取改用已有的 `CfgFlags`，与普通字段一样忽略大小写。

全表注册还需要 1004–1006 的逻辑及时间轴依赖。`DemoTableAbilities.Register` 复用现有 `ALDebugLog`、`ALApplyEffect`、`ALTimeline`、`TaskDebug`、`TaskApplyEffects` 和 `CatchSelf`，不改源表或生成物。中间两轮 `Logs/is004-vector.xml`、`Logs/is004-registered.xml` 均为 63/64、退出码 2，分别因未注册 `ALDebugLog`、`TaskApplyEffects` 产生错误日志。

## 验收条件

### AC-R004-01 注册与创建

分别注册 ASC 与属性集并查询，结果应与注册值一致；再以有效配置创建角色，断言句柄有效，等级、标签、初始值及钳制参数正确，且至少一个被授予的配套能力能够推进并执行逻辑。

### AC-R004-02 缺失数据降级

未知 ASC 配置返回有效骨架；缺失的属性集不阻塞其他属性集；默认 JSON loader 查询 ASC 或属性集返回空。不要将骨架创建成功当作完成配置加载。[历史需求](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/requirements/R004-runtime-asc-creation-from-luban.md)保留旧验收条目。
