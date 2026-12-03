# P001 配置数据包交付计划

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [修订接口的计划条目](#里程碑) | 正在进行 | 继承 `core-v2.0.0` [旧计划][old-plan] Unit 1；[旧审查](../designs/reviews/DR001-data-pack-and-item-contracts.md)已给修订建议，新契约未确认。 |
| [最小实现的计划条目](#里程碑) | 正在进行 | 继承 `core-v2.0.0` [旧计划][old-plan] Unit 2–7，按 [R006](../requirements/R006-data-pack-config.md) 修正数据源及多源演示。 |
| [验证与收尾的计划条目](#里程碑) | 正在进行 | 继承 `core-v2.0.0` [旧计划][old-plan] Unit 8；验收引用已建，证据尚无。 |
| 实施执行：前置落实、接口落地与最小实现 | 未开始 | 未授权开工，未建 Config 源码入口。 |
| 验收执行：测试、Demo 与构建验证 | 未开始 | 未授权开工，无 Config 实现可验收。 |

## 总目标与完成条件

本计划替代未开工的 [2026-08-01-001][old-plan]，记录推进顺序与进入条件，**不表示已经排期、分配或批准开工**。目标是在保留现有 [GAS/Luban](../designs/D012-luban-integration.md) 的前提下，先确认 Config 接口，再以本体与 DLC/mod 静态模拟跑通注册、合并、查询、诊断，最后按 R006 留存证据。最低切片跑通不等于 R006 全量交付；未交付项需明确接续或舍弃，不能随最小实现打勾。

不启动 Inventory、本地化、内容包编排、运行期 DLL/内容包分发、GAS 配置迁移、远程/热更源或非 Luban 表源。物品只是首个预定消费者，早期可在其自己的设计确认后用内存 provider 验证业务逻辑，不纳入 P001 的执行范围。

## 里程碑

| 计划条目 | 依赖与旧单元 | 产出与通过条件 |
|---|---|---|
| M1 修订接口 | 旧 Unit 1；先清楚处置[开工门槛](#依赖与阻塞) | 以 [D014 数据包接口](../designs/D014-data-pack-and-item-storage.md#数据包接口与合并)为评审稿。补齐字符串键、按包数据源、注册顺序、表级拒绝/包级聚合、查询与引用诊断；确认独立 asmdef 与 Core/GAS 边界。授权后才落接口、值类型、常量和测试骨架；Unity 编译通过且有接口评审结论才进入 M2。 |
| M2 最小实现 | 旧 Unit 2–7；依赖 M1 | 实现 `TableModel`、约定内省/合并、内存和 Resources 源；单包读表后扩到本体、DLC、mod，纯数据覆盖复用本体行类型。用新建合规表串起模板、gen、编译后引导及 Demo；能复现覆盖、废除和诊断，且旧 GAS 链路不变。File/Addressables 仍是 [R006 加载目标](../requirements/R006-data-pack-config.md#加载与工具)，不得以最小切片替代验收。 |
| M3 验收与收尾 | 旧 Unit 8 并接续 Demo、工具及平台验收；依赖 M2 | 独立零 GAS/Demo 测试与 Demo Play Mode 均留下实际证据；核对新模板/差异工具与生成产物，记录 Mono/IL2CPP 和字符串键成本，明确验收结果与未交付项。 |

M2 演示可用内存源先验证纯逻辑，再用 Resources 验真实生成数据。新表可以借鉴 `unit` 业务语义，**不复用旧表结构**，必须用字符串 `ID`、`is_void` 和完整行；静态模拟不附带同名行类型副本。模板初始化只创建缺失文件。对依赖 CLR 类型发现的 gen 后处理，等 Unity 编译生成行代码后再生成入口；不在 gen 脚本尾部直接执行依赖尚未编译类型的反射步骤。比较 schema 输出列和键差异；新包在 Demo 自身启动引导中注册，不改 GAS 基类。

## 依赖与阻塞

- [D014 开工门槛](../designs/D014-data-pack-and-item-storage.md#数据包开工门槛)：确认 Luban Unity 依赖 commit 与生成形状基准；验证 `string` index、ref 与回退路线；确认 Demo 架构 ID `1` 处置（旧建议为先保留 ID，Demo 接入前实际验证）。现有 CLI 不再是下载阻塞。
- M1 还要确认逐包优先级检查、表级原语与诊断签名、枚举方式；表名/程序集命名映射与正式打包策略仍未定，若只用夹具不把参考路径固化成框架协议。
- A1/零分配分组索引是物品相关条件，不是 Config 前置。File、Addressables 或平台结果未落实时，R006 对应范围不得标为已交付。

## 验收追踪

| 证据 | 追踪项 |
|---|---|
| 零 GAS/Demo 的 EditMode / 运行时测试：模拟生成行、内存源、分离的 Resources 用例，含空表/缺表、有效与总计数、同级稳定性、逐表失败无污染 | [注册合并](../requirements/R006-data-pack-config.md#ac-r006-01-注册合并) · [废除反转](../requirements/R006-data-pack-config.md#ac-r006-02-废除反转) · [拒绝与诊断](../requirements/R006-data-pack-config.md#ac-r006-03-拒绝与诊断) |
| 模板复制不覆盖、生成入口与引导可编译、schema 差异诊断；Demo Play Mode 多源演示以及无手写加载的代码检查 | [生成与接入](../requirements/R006-data-pack-config.md#ac-r006-04-生成与接入) |
| 记录 Player/Editor 版本、后端、数据规模与实测；保存 Mono/IL2CPP 对照、反射保留检查与数字/字符串基线 | [平台与成本](../requirements/R006-data-pack-config.md#ac-r006-05-平台与成本) |

历史入口：[旧计划][old-plan] · [旧审查及修订沿革](../designs/reviews/DR001-data-pack-and-item-contracts.md)。

[old-plan]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/plans/2026-08-01-001-feat-data-pack-interfaces-plan.md
