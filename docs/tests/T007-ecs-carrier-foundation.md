# T007 D016 切片 A–C 验收记录

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [独立宿主的包隔离](#执行结果) | 已完成 | 未发布工作区，2026-12-06：Core 单装与 Core + ECS 无 GAS 宿主均通过。 |
| [ECS 权威存储与生命周期](#执行结果) | 已完成 | 未发布工作区，2026-12-06：EditMode 专项 10/10 通过。 |
| [Core 与旧 GAS 回归](#执行结果) | 已完成 | 未发布工作区，2026-12-06：Core 343/343、GAS 冒烟 15/15。 |
| [切片 B：属性、规则与来源 Tag](#切片-b-验收) | 已完成 | 未发布工作区，2026-12-06：ECS A–B 18/18、Core 装配 41/41、GAS 冒烟 15/15。 |
| [生产快照联验](#切片-c-验收) | 已完成 | 未发布工作区，2026-12-06：独立宿主均通过，Unity EditMode 专项共 101 项通过。 |
| [GAS 单属性集接入](#gas-单属性集接入验收) | 已完成 | 未发布工作区，2026-12-09：生产 GAS 11/11、ECS 42/42 通过。 |
| [GAS 多属性集接入](#gas-多属性集接入验收) | 已完成 | 未发布工作区，2026-12-09：GAS 171/171、ECS 43/43 通过，另验证 Demo 宿主挂载。 |

## 范围

- NF.Core → 架构与消息 → `Architecture`
- NF.ECS → World 与 ECS 执行 → `ECSRuntimeService`
- NF.ECS → ECS Carrier、Trait 与索引 → `ECSCarrierService`
- NF.ECS → 通用属性、规则与 Tag → `ECSTagService`

依据 [AC-R013-01 的 A 部分](../requirements/R013-ecs-carrier-extension.md#ac-r013-01-无-gas-的-ecs-后端)及 [D016 开工前验证点](../designs/D016-ecs-carrier-snapshot.md#开工前验证点)。实现入口见 [I004](../implementations/I004-ecs-carrier-foundation.md)。

## 执行结果

**环境：** Windows，Unity `2022.3.62f2c1`，基于 `e67dd01` 的未发布工作区（含既有 D015 变更与本切片）；本地包，不使用发布标签。仓库 `recompile_status` 最终为 `completed`、`failed=false`、`errors=[]`。初次编译暴露两处接线问题：Entities 代码生成要求程序集显式引用 Collections，新测试程序集须与既有 GAS 测试分目录；修正后复编译并重新执行下表。

| 检查 | 步骤及预期 | 实际结果 |
|---|---|---|
| 独立 Core | 在新宿主用绝对 `file:` 路径仅安装本地 Core，批处理初始化默认架构，创建和查询实例后关闭。锁文件不应引入 NF.ECS 或 Entities。 | **通过**：退出码 `0`，锁文件仅 Core 和 JSON 内置模块。日志 `Temp/nf-d016-a-core-smoke.log`，标记 `D016_CORE_ONLY_SMOKE_PASS`。 |
| 独立 Core + ECS | 另一新宿主通过绝对 `file:` 路径显式安装同工作区 Core 与 ECS，在普通 Editor 脚本装配服务；验证私有 World、默认 World 不变、类型与 Tag 键可登记、实例批次不受理、关闭释放 World。 | **通过**：退出码 `0`；锁文件含本地 Core、ECS、Entities `1.3.15` 和 Collections `2.5.7`，无 GAS。日志 `Temp/nf-d016-a-ecs-smoke.log`，标记 `D016_ECS_ONLY_SMOKE_PASS`。 |
| ECS 权威存储 | [ECSCarrierStorageTests.cs](../../Assets/Tests/ECSCarrier/ECSCarrierStorageTests.cs) · 按 `NexusFramework.ECS.Tests` 程序集异步执行 EditMode，检查注册顺序、错配拒绝、启动回滚、关闭准备、重复生命周期调用、World 已释放、双架构隔离、Trait 重挂不覆盖，以及销毁后仅原域复用且旧实体失效。 | **10/10 通过**；原始结果 `Temp/nf-d016-a-ecs-editmode.json`。未借用 Base 存储或 R012 快照夹具来验证 ECS 实体。 |
| Core 回归 | 按 `testName` 筛选 `NexusFramework.Core.Tests` 异步执行 EditMode，验证 Core 装配、ID、Carrier、Trait、Tag 等原有用例。 | **343/343 通过**；327.25 秒；原始结果 `Temp/nf-d016-a-core-editmode.json`。 |
| 旧 GAS 回归 | 按 `testName` 筛选 `GASSmokeTests` 异步执行 EditMode。 | **15/15 通过**；原始结果 `Temp/nf-d016-a-gas-smoke.json`。不代表战斗数值回归通过。 |

以上三组 EditMode 结果均无失败、跳过或不确定项。

## 切片 B 验收

**环境：** Windows，Unity `2022.3.62f2c1`，同一未发布工作区，含 A–B。仓库脚本编译完成，无错误。

| 检查 | 步骤及预期 | 实际结果 |
|---|---|---|
| ECS 属性、规则与来源 Tag | 在 [ECSCarrierStorageTests.cs](../../Assets/Tests/ECSCarrier/ECSCarrierStorageTests.cs) 的非战斗宿主中验证属性集同名键隔离、脱离存储的值副本、规则共享阶段前态、失败只影响目标槽、执行期禁止关闭或修改，以及固定与来源 Tag 独立、去重和组合反查。 | **18/18 通过**（含 A 的 10 项）；原始结果 `Temp/nf-d016-b-ecs-editmode.json`。 |
| Core 生命周期 | 异步运行 `ArchitectureCompositionTests`；验证工厂在执行保护期间拒绝销毁和重置，退出保护后可正常清理。 | **41/41 通过**；原始结果 `Temp/nf-d016-b-core-editmode.json`。 |
| 旧 GAS 冒烟 | 异步运行 `GASSmokeTests`，检查原有装配和基础路径。 | **15/15 通过**；原始结果 `Temp/nf-d016-b-gas-smoke.json`。 |

三组均无失败、跳过或不确定项。B 的内部权威路径在仓库的 ECS 专用测试程序集验证，未重跑独立 UPM 宿主；生产公开快照仍不在本轮覆盖范围。

## 切片 C 验收

**环境：** Windows，Unity `2022.3.62f2c1`，本地未发布的 A–C 工作区。Unity 脚本编译完成，无错误。

| 检查 | 覆盖 | 实际结果 |
|---|---|---|
| 生产 ECS 回归 | [ECSFrameTests](../../Assets/Tests/ECSCarrier/ECSFrameTests.cs) 验证跨批次依赖、跨帧可见性、代次绑定、快照枚举、暂停与延迟关闭、同帧抵消、Tag 通知；[ECSAtomicFrameTests](../../Assets/Tests/ECSCarrier/ECSAtomicFrameTests.cs) 验证原子提交及写入与恢复故障。 | **29/29 通过**（含 A–B）；`Temp/nf-d016-c-ecs-editmode.json`。 |
| Core 与旧 GAS 回归 | `ArchitectureCompositionTests`、`CarrierTypeDomainTests`、`CarrierSnapshotTests`、`GASSmokeTests`。 | 分别 **43/43、7/7、7/7、15/15 通过**；结果存于 `Temp/nf-d016-c-*.json`。 |
| 独立 Core 单装 | 用本地包安装，验证默认架构创建、查询和关闭，锁文件不引入 ECS 或 Entities。 | **通过**，退出码 `0`；`Temp/nf-d016-c-core-smoke.log`。 |
| 无 GAS 的独立 Core + ECS | 普通 Editor 脚本经公开接口执行跨提交创建、规则读写、Tag 与 DTO；检查封口后仍不可见、下一次开帧的回执可查，并在回调中请求关闭。锁文件不引入 GAS。 | **通过**，退出码 `0`；`Temp/nf-d016-c-ecs-smoke.log`。 |

本轮 EditMode 专项共 101 项通过，无失败、跳过或不确定项，未重跑完整仓库测试程序集。

## ECS 与 GAS 关键回归复测

**环境：** Windows，Unity `2022.3.62f2c1`，2026-12-07，当前未提交工作区。首轮编译发现测试把返回 `void` 的 `TryCancel` 当作布尔值；改为推进后断言清理结果，复编译无错误。

| EditMode 筛选 | 本轮新增断言 | 最终结果 |
|---|---|---|
| 程序集 `NexusFramework.ECS.Tests` | [公开快照与规则](../../Assets/Tests/ECSCarrier/ECSFrameTests.cs)：封口前后查询一致性、类型/Trait/Tag 反查、来源 Tag 移除通知、销毁与 ID 复用，以及跨实体规则读取修改前的值。 | **31/31 通过**，新增 2 项。 |
| 名称 `NexusFramework.GAS.Tests` | [技能](../../Assets/Tests/ECS/TimelinePipelineTests.cs)：父标签门控、失败无激活副作用、取消后拥有标签和任务清理；[效果](../../Assets/Tests/ECS/EffectPipelineTests.cs)：帧/回合截止边界、自然移除、属性回落与事件交付。 | **152/152 通过**，新增 3 项。 |

两组均无失败、跳过或不确定项。未覆盖 GAS 扣费与冷却、效果授予技能后回收，也未执行 PlayMode、Player/IL2CPP 或独立宿主验证。

## 切片 D 迁移前置验证

**环境：** Windows，Unity `2022.3.62f2c1`，2026-12-07，当前未提交工作区。脚本编译无错误。

| EditMode 筛选 | 验证内容 | 结果 |
|---|---|---|
| 程序集 `NexusFramework.ECS.Tests` | [ECSWorldExtensionTests](../../Assets/Tests/ECSCarrier/ECSWorldExtensionTests.cs) 用真实 ECS 帧验证扩展复用根实体、同帧创建与接入、销毁目标冲突、回收与 ID 归还顺序、故障及延迟关闭。测试扩展不含 GAS。 | **36/36 通过**，含 5 项扩展用例；`Temp/nf-r013-d-foundation-ecs.json`。 |
| 名称 `NexusFramework.GAS.Tests` | [事件桥](../../Assets/Tests/Runtime/Events/EventBridgeTests.cs) 验证两旧 World 的派发和关闭互不影响；[效果回归](../../Assets/Tests/ECS/EffectPipelineTests.cs) 验证旧 `DestroyGASCarrier` 移除来源关联的生效效果和待处理请求，存活目标的属性回落、Tag 清除，周期实例释放后原型仍可使用，以及自然到期和来源销毁均只移除随效果回收的授予技能。 | **156/156 通过**；`Temp/nf-r013-d-foundation-gas.json`。 |

两组均无失败、跳过或不确定项。这不是 AC-R013-03 的 D 验收：真实 GAS 仍未接入 NF.ECS 的根和帧，未运行迁移后的独立宿主或 Demo。

## 切片 D 编译修正复验

Unity `2022.3.62f2c1`：切换后的工作区重新编译成功，`failed=false`，错误列表为空。EditMode 中 `NexusFramework.ECS.Tests` **42/42** 通过（含 `BattleRuntimeTests` 的 6 项），`EventBridgeTests` **4/4** 通过。未运行生产 `GASArchitecture` 的端到端验收、独立 UPM 宿主或 Demo Play Mode。

## 切片 E：生产 GAS 施法回归

**环境与步骤：** Windows，Unity `2022.3.62f2c1`，2026-12-08。重新编译无错误；以 `NexusFramework.GAS.Tests` 名称筛选异步运行 EditMode，共 **160 项，158 通过、2 失败**，无跳过。仅两个新增场景失败，既有 156 项均通过。

| [生产宿主夹具](../../Assets/Tests/Runtime/ProductionGASRegressionTests.cs) | 预期与实测 |
|---|---|
| 同一固定步提交两个独立技能，各耗 7，初始法力 10 | 预期仅激活一次、发布后剩 3；实测两次激活，法力变为 0。激活系统先集中判断资格，再执行激活逻辑；费用检查读到的是尚未更新的当前值。 |
| 同样提交，初始法力 20 | **通过**：两次激活、剩 6；执行后但发布前仍读旧值。两个回执完成时已能读到新值，激活通知到达时两个回执均已完成。 |
| 时间轴第 2 帧扣费和施加伤害 | **通过**：零步宿主帧和任务前均不提前施加；封口后仍读旧值，开帧后法力 `10 → 3`、生命 `40 → 31`，属性事件回调重读到已发布值；下一逻辑步的另一技能因费用不足未激活。 |
| 时间轴第 2 帧施加共享冷却，法力足够 | **失败**：第一个技能在冷却资格检查时即未激活；Editor 日志确认 `AscHasAnyTags` 访问生产角色上不存在的旧 `BFixedTag` 缓冲区。尚未验证冷却生效后的阻挡，更不构成同一逻辑 tick 内冷却冲突的验收。 |

首轮只新增测试，未修改生产实现；失败断言原样保留。配置来自程序注册，未读取实际 Luban 表，未运行 Demo Play Mode。

### 两处生产缺陷修复复测

Windows，Unity `2022.3.62f2c1`，2026-12-08。重新编译无错误；异步运行 EditMode，按名称筛选 `NexusFramework.GAS.Tests` **161/161 通过**（含 5 项生产回归），按程序集筛选 `NexusFramework.ECS.Tests` **42/42 通过**，无失败、跳过或不确定项。

- 同一逻辑步的两个技能分别耗费 7 点法力：初始 10 时只激活一次并剩 3；初始 20 时两次均激活并剩 6。封口后仍读旧值；回执完成和属性事件回调读取已发布值，时间轴任务仍在配置的第 2 帧执行。
- 法力足够时，共享冷却在时间轴任务执行后生效，阻止下一逻辑步的另一技能；自然到期后同一技能重试成功。另有两个效果共享标签的独立失活测试：不销毁效果，第一次失活保留标签，第二次失活移除标签。

未测试同一逻辑步内在两次判定之间安装冷却，以及真实 Luban 表或 Demo Play Mode。

## GAS 单属性集接入验收

Windows，Unity `2022.3.62f2c1`，2026-12-09，未发布工作区。脚本重新编译无错误；异步运行 `ProductionGASRegressionTests` **11/11** 通过、`NexusFramework.ECS.Tests` **42/42** 通过，均无失败、跳过或不确定项。接入实现见 [I004](../implementations/I004-ecs-carrier-foundation.md#gas-单属性集接入)。

- 通过生产 `GASArchitecture` 配置创建角色：两个技能在同一固定步各扣 7，初始法力为 10 时仅激活一次（余额 3），为 20 时激活两次（余额 6）。封口后 GAS 查询和通用 Trait 查询都仍读旧值；发布后两条查询一致，回执可读新值。
- 时间轴扣费、伤害与冷却仍按原阶段生效，属性事件回调重读到已发布值。新增用例确认普通批次挂载、摘除、直接写和原子写均不能修改迁移属性；第二个角色不受扣费影响，未迁移属性集仍可挂载和查询。
- 本轮未运行完整项目测试、Demo Play Mode 或真实 Luban 表；未验收多套属性集全部迁移。

## GAS 多属性集接入验收

Windows，Unity `2022.3.62f2c1`，2026-12-09，未发布工作区。最终复编译无错误。首轮边界测试编译时误把 Tag Code 传给字符串查询，修正为 Tag 键后复测。

| 检查 | 实际结果 |
|---|---|
| GAS EditMode（名称 `NexusFramework.GAS.Tests`） | **171/171 通过**，其中生产专项 **14/14**，不重复计数。两套配置集可同挂且同 Code 不串值；配置 ID 与战斗 Code 不同仍能定位；缺失配置引用保留降级，未知字段和重复挂载被拒绝，缺费用槽不激活，后挂字段首个快照包含已生效的持续效果。同 tick 扣费、时间轴、冷却与发布回调均通过。 |
| ECS EditMode（程序集 `NexusFramework.ECS.Tests`） | **43/43 通过**。新增用例验证键规范化、整组校验失败不部分挂载、未挂载槽不补零、按键属性和类型化 Trait 共用快照。 |
| Demo 宿主（Editor 脚本，零步长手动推进） | 使用实际 `DemoGameArchitecture` 登记、创建并挂载。玩家读到 `500 HP / 200 MP / 30 Attack`，敌人读到 `450 HP`，无 MP 或 Attack。未进入场景 Play Mode。 |

两组 EditMode 无失败、跳过或不确定项。实现见 [I004](../implementations/I004-ecs-carrier-foundation.md#gas-多属性集接入)。本轮未使用真实 Luban 表，也未验证技能配置回调抛异常时的整角色回滚；异常仍按既有帧故障处理，不发布候选快照。

## 未覆盖

未对不实现协调接口的第三方 `IArchitecture` 做宿主集成测试；已覆盖运行时与 Tag 错配时不保留 World。未验证负载预算、最低编辑器版本、Player/IL2CPP、正式发布包组合及完整 GAS 迁移。
