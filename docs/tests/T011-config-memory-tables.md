# T011 独立 Config 与 Memory 表切片验证

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [独立宿主和内存源](#执行结果) | 已完成 | 未发布工作区（基线 `0e085f2`）：Unity EditMode 首轮 18 例通过；审查修正后 25 例通过。 |
| Resources、正式生成接入与平台验收 | 未开始 | 不属于 Memory 切片，不计入本次结果。 |

## 范围

- `NexusFramework.Config` → 配置与数据包 → `TableModel`、`DataPackRowBinding`、`MemoryDataPackSource`。

关联 [I008 实现](../implementations/I008-config-memory-tables.md) 与 [P001 M2](../plans/P001-data-pack-delivery.md#里程碑)。这轮覆盖 [R006 AC-01](../requirements/R006-data-pack-config.md#ac-r006-01-注册合并)、[AC-02](../requirements/R006-data-pack-config.md#ac-r006-02-废除反转)、[AC-03](../requirements/R006-data-pack-config.md#ac-r006-03-拒绝与诊断) 的内存场景，不代替完整验收。

## 执行结果

环境：Windows，Unity `2022.3.62f2c1`，Luban Unity `1.2.0`（`061314200e2f03307c4d90b448e1de7b85431905`），Unity EditMode。通过 `recompile` 请求编译，`recompile_status` 返回 `completed`、`failed: false`、空错误列表；以 `run_tests --mode editor --filter NexusFramework.Config.Tests --filter_type assembly --async_tests true` 执行，并读取 `test_status`。用例源码：[TableModelTests.cs](../../Assets/Tests/ConfigDataPacks/TableModelTests.cs)。

- 首轮：18 例通过，0 失败、0 跳过。
- 审查修正后：重新编译无错误，**25 例通过，0 失败、0 跳过**。新增 7 例验证非法 ID 短路、节点读取异常不阻断同包其他表、加载/解码回调不能同步关闭宿主、字符串伪空值拒绝、查询诊断去重与停用后的生命周期边界。

| 验证点 | 预期与实测 |
|---|---|
| 注册合并 | 无 GAS/ECS/Demo 的宿主通过 `GetModel<TableModel>()` 读表；本体 10 行，覆盖一行并追加一行后为 11。同名异命名空间共存，同级最后注册者胜，缓存视图读取新值。 |
| 废除、计数和缓冲 | 废除后返回默认值，普通查询、复制与有效计数不可见，总数不变；后续同键有效行恢复，旧缓冲和借出行不被改写。 |
| 包与表失败边界 | 包级拒绝不触发 I/O 或推进优先级；全表失败但已受理的包保留身份和优先级；重复表不加载。末行缺列时原表完全不变，同包另一张表可提交；加载/解码异常定位到表，注册重入拒绝。 |
| 行、结构和输入边界 | 重复键、未知命名空间、代为新增、大小写或分隔符非法、错列、缺列、错误/越界整数、纯数据新表与不兼容结构按原因拒绝。相容声明沿用第一存储类型；空数组成功，CLR 缺表和 JSON `null` 分开诊断，显式源缺表不回落到默认源。 |
| 合并后引用 | 引用读取覆盖后的有效行；诊断区分废除、无此键、缺表及错误类型，携带完整来源与目标上下文，并对重复失败去重。 |

本轮使用小型强类型解码夹具和 Memory JSON；**未执行** Resources、正式 Luban 生成引导、多种 I/O 源、两类真实业务配置接入、源码交付终审、Mono/IL2CPP Player、十万行成本。M1 的临时真实生成行绑定证据见 [T010](T010-config-m1-readiness.md)，不计入本轮通过数。
