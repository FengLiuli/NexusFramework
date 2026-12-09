# T006 D015 内核服务修复验收记录

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [M1：核心接口与 NF 分层](#m1-verification) | 已完成 | 未发布工作区，2026-12-05：Unity 编译成功、专项回归通过；未完成全量套件。 |
| [M2：ID 通用域与业务域归属](#m2-verification) | 已完成 | 未发布工作区，2026-12-05：最终版编译无错误，11 组专项通过。 |
| [M3：Carrier 实例按类型分域](#m3-verification) | 已完成 | 未发布工作区，2026-12-05：编译无错误，12 组专项通过。 |
| [M4：集成回归](#m4-verification) | 已完成 | 未发布工作区，2026-12-05：全量 EditMode 和独立 Core 通过；Demo 链路通过，战斗数值已知问题仍复现。 |

## 范围

- NF.Core → 架构与消息 → `Architecture`、`ArchitectureFactory`
- NF.Core → Identity 与 Tag → `IDService`、`IDModel`、`BaseTagService`、`BaseTagModel`
- NF.Core → Carrier、Trait 与索引 → `BaseCarrierService`、`BaseCarrierModel`、`CarrierBatchExecutor`、`MMCUtility`
- NF.GAS → 架构与 ECS 调度 → `GASArchitecture`
- NF.GAS → Carrier、Tag 与桥接 → `EcsTagService`

参照 [P002 M1](../plans/P002-core-service-composition-fix.md#m1)和 [R012 验收条件](../requirements/R012-core-service-composition.md#验收条件)。实现变更见 [I003](../implementations/I003-core-service-composition-fix.md)。本页不复用 T005 的历史测试数字。

<a id="m1-verification"></a>

## M1：2026-12-05，Unity 编辑模式

**环境：** Windows、Unity `2022.3.62f2c1`，本仓库宿主。对象为基于 `e67dd01` 的 M1 未提交工作区，包括 Model 所有权修正。仓库 [Tests.asmdef](../../Assets/Tests/Tests.asmdef) 引用 GAS 和 Entities，不能用这些结果代替独立 Core 包宿主验证。

**步骤：** 用 `unity command recompile` 触发脚本编译，检查 `recompile_status`。对下表各筛选条件单独执行 `unity command run_tests --mode editor --filter <筛选条件> --async_tests true`，等待 `test_status` 进入 `completed` 后核对数量。验证七处搬迁的 `.meta` GUID 与基线一致，并检查 Core 下 58 份 `.meta` 无重复 GUID、没有孤立文件。

| 验证项 | 前置与可观测预期 | 实际结果 |
|---|---|---|
| Core / GAS / 测试脚本编译与资产迁移 | 使用原包与程序集边界；编译无错误，源码移动后原 GUID 不变。 | **通过**：`status=completed`、`failed=false`、`errors=[]`；七处搬迁均保留 GUID。 |
| [装配和组件依赖](../../Assets/Tests/Core/ArchitectureFactoryTests.cs) · `ArchitectureCompositionTests` | 在默认和手工组装中逐个缺省 Model / Utility；启动前诊断给出缺项和依赖者。替换 ID 实现不需要默认 ID Model；额外的默认服务不能接入已选服务的 Model。独立 ID 服务转正式装配后映射保留，关闭后不能再发号。 | **通过 29/29**。 |
| [标识](../../Assets/Tests/Core/IDServiceTests.cs) · `IDServiceTests` | 混合发号和显式绑定共享占用；冲突不覆盖，关闭清理。M1 保留旧的 `carrier.instance` 复用规则，不提前替换 M3 的预期。 | **通过 13/13**。 |
| [MMC](../../Assets/Tests/Core/CarrierMmcTests.cs)与[可控帧](../../Assets/Tests/Core/CarrierSnapshotTests.cs) · `CarrierMmcTests`、`CarrierSnapshotTests` | 走 `IMMCUtility`；五阶段顺序、非法输入不写入与旧预期一致。复用批次执行器的快照夹具仍在下一帧发布。 | **通过**：27/27、7/7。 |
| [Trait 存读](../../Assets/Tests/Core/CarrierTraitSerializationTests.cs)与[索引](../../Assets/Tests/Core/CarrierIndexTests.cs) · `CarrierTraitSerializationTests`、`CarrierIndex` | Trait 值与稳定键引用往返，销毁清理索引并维持事件顺序。 | **通过**：9/9、26/26。 |
| [托管 Tag](../../Assets/Tests/Core/CoreTagTests.cs) · `CarrierTagService`、`CarrierManagerTagApiTests`、`TagRuntimeIndexTests` | 托管 Model 拆分后仍保持挂载正反向查找、批量、祖先链与关闭清理语义。 | **通过**：55/55、25/25、10/10。 |
| [GAS 冒烟](../../Assets/Tests/Smoke/GASSmokeTests.cs)与 [ECS Tag](../../Assets/Tests/Services/EcsTagServiceTests.cs) · `GASSmokeTests`、`EcsTagServiceTests` | 不装配托管 Tag Model 的 GAS 架构仍能启动、建立 Carrier 与 Entity 映射；既有销毁保护、固定 Code 和 Tag 行为不变。 | **通过**：15/15、23/23。 |

上表每轮失败、跳过和不确定用例均为 0。此前的 `NexusFramework.Tests` 全量执行在等待结果时取消，没有终态统计，不能记作通过。独立 Core UPM 宿主、Demo Play Mode 和全量集成回归留在 M4；M2 的通用授权和 M3 的按类型分域未实施、未验证。外部项目及发布兼容矩阵本轮未验证。

### M1 补验：存档 DTO 移入 API

同一工作区、同版本 Unity。迁移 [`CarrierSerializationData.cs`](../../Assets/NexusFramework/API/CarrierSerializationData.cs) 后，脚本与 `.meta` 的 SHA-256 均与移动前一致，原 GUID 保留。Unity 报告 `up_to_date`；重新运行 `CarrierTraitSerializationTests`，**9/9 通过**，失败、跳过、不确定均为 0。

<a id="m2-verification"></a>

## M2：2026-12-05，Unity 编辑模式

在 Windows、Unity `2022.3.62f2c1` 上验证基于 `e67dd01` 的 M2 未提交工作区。`recompile_status` 最终为 `up_to_date`，`failed=false`、`errors=[]`。用 M1 相同的异步筛选方式依次运行下表各组，均等到 `completed`。

| 组 | 核对事项 | 通过 |
|---|---|---:|
| `ArchitectureCompositionTests` | 域声明冲突、同实例多契约只授予一次、其他 ID 服务凭证被拒、`IDService.Init` 前应用写入正常且失败时清除、关闭与启动失败撤权、独立已占用域不被覆盖。 | 40/40 |
| `IDServiceTests` | 正反查、占用冲突、回收与凭证校验。未创建子域不能抢占；同名凭证不能跨服务替换；Carrier 单域复用保持且实例类型只在 Carrier Model。 | 11/11 |
| `CarrierMmcTests` / `CarrierSnapshotTests` | 数值计算及快照批次回归。 | 27/27、7/7 |
| `CarrierTraitSerializationTests` / `CarrierIndex` | 稳定键存读、索引、销毁清理与事件顺序。 | 9/9、26/26 |
| `CarrierTagService` / `CarrierManagerTagApiTests` / `TagRuntimeIndexTests` | Base Tag 归一化、祖先链、挂载查找与清理。 | 55/55、25/25、10/10 |
| `EcsTagServiceTests` / `GASSmokeTests` | 固定 Code 保持、GAS Tag 仅保留自有域、实体映射与销毁行为不变。 | 24/24、15/15 |

11 组共 **249/249** 通过，失败、跳过、不确定均为 0。本轮未执行全量套件、独立 Core UPM 或 Demo Play Mode；各 Carrier 类型实际分域与分域回收尚未实现，留到 M3。

<a id="m3-verification"></a>

## M3：2026-12-05，Unity 编辑模式

在 Windows、Unity `2022.3.62f2c1` 上验证基于 `e67dd01` 的 M3 未提交工作区。参照 [P002 M3](../plans/P002-core-service-composition-fix.md#m3)；`recompile_status` 最终为 `completed`，`failed=false`、`errors=[]`。沿用 M1 的异步筛选逐组执行，均已完成。

| 组 | 核对事项 | 通过 |
|---|---|---:|
| [`CarrierTypeDomainTests`](../../Assets/Tests/Core/CarrierTypeDomainTests.cs) | 规范化类型键、跨类型句柄唯一性、分区实例和 Trait 反查、销毁后只在原域复用、故障索引不回收、嵌套批次延期、多类型稳定键存读，以及恢复回调不能把存档 Tag 挂到替代实例。 | 6/6 |
| [`IDServiceTests`](../../Assets/Tests/Core/IDServiceTests.cs) | 以通用共享游标测试替换跨类型复用预期；验证开域需授权、共享域拒绝绑号与按键发号、原域回收、架构间隔离，以及游标耗尽后不回绕。 | 12/12 |
| `ArchitectureCompositionTests` | 装配、域权限、回滚与替代服务契约回归。 | 40/40 |
| `CarrierMmcTests` / `CarrierSnapshotTests` | 数值与快照批次回归。 | 27/27、7/7 |
| `CarrierTraitSerializationTests` / `CarrierIndex` | 稳定键存读、注册索引、销毁清理与事件顺序。 | 9/9、26/26 |
| `CarrierTagService` / `CarrierManagerTagApiTests` / `TagRuntimeIndexTests` | 托管 Tag 正反查、祖先链及生命周期。 | 55/55、25/25、10/10 |
| `EcsTagServiceTests` / `GASSmokeTests` | 固定 Code、实体映射、销毁保护及 GAS 冒烟。 | 24/24、15/15 |

12 组共 **256/256** 通过，失败、跳过、不确定均为 0。本轮未执行全量套件、独立 Core UPM 或 Demo Play Mode，留到 M4。

<a id="m4-verification"></a>

## M4：2026-12-05，集成回归

**环境：** Windows，Unity `2022.3.62f2c1`；基于 `e67dd01` 的未发布工作区。独立宿主引用同一工作区的 Core 包，不是从 `2.1.0` 发布标签安装。

| 检查 | 方法与预期 | 实际结果 |
|---|---|---|
| 全量 EditMode | 编译后按程序集筛选 `NexusFramework.Tests`，异步执行，等待终态。 | **492/492 通过**，失败、跳过、不确定均为 0，338.95 秒。原始结果位于本地 `Temp/nf-m4-editmode.json`。 |
| 独立 Core UPM | 创建只有本地 Core 依赖的新宿主，不安装 GAS 或 Entities、不添加 `csc.rsp`。以批处理启动工厂默认组合，检查异类型句柄、同类型复用、保留域权限、Trait/Tag、MMC、存读和关闭。 | 首次因相对包路径解析错误未启动；改用绝对包路径后**通过**。锁文件仅有 `com.nexusframework.core` 和内置 `com.unity.modules.jsonserialize@1.0.0`，日志出现 `P002_M4_CORE_ONLY_SMOKE_PASS`，退出码 0。重跑证据位于本地 `Temp/nf-m4-core-8rDuHj/core-smoke-retry.log`。 |
| Demo Play Mode | 打开 [EmberheartDemo](../../Assets/Demo/Scenes/EmberheartDemo.unity)，确认角色创建，读 `F1` 基线，提交 `Q` 火球请求，重读数值并退出。 | **链路通过**：玩家/敌人句柄为 `1`/`2`，技能 `1001` 进入火球逻辑，退出记录 `Shutting down`。**数值未通过**：施法前主角 HP 500、MP 200，敌人 HP 500；施法后分别为 450、200、500，与日志宣称的伤害和消耗不符；四项技能授予仍报参数为空。与 [2.1.0 的已知问题](../issues/IS002-gas.md#demo-技能参数与输出不一致)现象一致，不据此判断根因。 |

发布版本和外部项目的源码兼容未裁决；未执行 Player/IL2CPP、最低编辑器版本、全部替换服务矩阵或旧档迁移验收。Demo 数值问题沿用 IS002 跟踪，不作为本次 Core 分域与 GAS 接线修复的通过项。

## 组件源码收拢复验

2026-12-06，Windows / Unity `2022.3.62f2c1`，同一未发布工作区。迁移细节见 [I003](../implementations/I003-core-service-composition-fix.md#组件源码收拢)。本轮独立记录，不覆盖 M4。

| 检查 | 结果 |
|---|---|
| 源文件和 Unity 元数据 | Core C# 源文件 46 → 31；移除的脚本 GUID 未在项目资产中找到引用，保留的 31 份脚本 `.meta` 哈希不变。 |
| 仓库编译与全量 EditMode | 编译无错误；`NexusFramework.Tests` **492/492 通过**，失败、跳过、不确定均为 0，328.65 秒。原内部索引用例改由 `BaseTagHierarchyTests` 通过 `ITagService` 验证（10/10）；同次全量包含 Carrier 分域、批次、存读、ID 授权和 GAS 冒烟。原始结果：本地 `Temp/nf-consolidate-editmode.json`。 |
| 独立 Core 宿主 | 沿用 M4 的仅 Core 宿主和冒烟步骤，包解析仍仅包含 Core 与内置 JSON 模块；出现 `P002_M4_CORE_ONLY_SMOKE_PASS`，退出码 0。日志：本地 `Temp/nf-consolidate-core-smoke.log`。 |

未重跑 Demo Play Mode、Player/IL2CPP 或外部项目的源码兼容测试。
