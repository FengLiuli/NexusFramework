# P001 配置数据包交付计划

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [M1 接口评审](#里程碑) | 已完成 | 未发布工作区：[D014](../designs/D014-data-pack-and-item-storage.md#配置与数据包) 已定稿；[T010](../tests/T010-config-m1-readiness.md) 记录 Unity 生成行绑定和 UPM 钉定解析通过。 |
| [M2 独立表能力](#里程碑) | 已完成 | 未发布工作区：[Memory](../tests/T011-config-memory-tables.md) 与 [Resources](../tests/T012-config-resources-tables.md) 验证通过；已从真实 Luban 工作簿生成并注册，不代表正式生成引导或 R006 全量通过。 |
| [M3 跨模块配置接入](#里程碑) | 已完成 | 未发布工作区：[T013](../tests/T013-config-cross-domain-tables.md) 记录物品和战斗效果复用生成与注册、覆盖与换源一致，Config 核心在扩展时未改。 |
| [M4 实现质量审查与交付验收](#验收追踪) | 已完成 | 未发布工作区，按调整后的范围结项：[正式接入](../tests/T014-config-production-onboarding.md)、[File](../tests/T015-config-file-source.md)、[本地 Addressables](../tests/T017-config-addressables-source.md) 及 [Windows Mono 与十万行基线](../tests/T016-config-player-probes.md)通过；[独立审查](../implementations/reviews/IR001-config-delivery-review.md)已复核。 |
| [IL2CPP 对照验证](../tests/T016-config-player-probes.md#取消项与验证边界) | 舍弃 | 未发布工作区：按用户决定取消本期验证，未构建、未运行，不计作通过。 |

## 总目标与完成条件

本计划替代未开工的 [2026-08-01-001][old-plan]，记录推进顺序与进入条件，**不表示已经排期、分配或批准开工**。交付目标是独立表能力和可供不同模块复用的配置流程。按 [R006](../requirements/R006-data-pack-config.md) 分别提交独立功能、跨模块接入和源码审查证据；功能通过不能替代实现质量审查，最小切片也不等于全量交付。

首期以物品定义和战斗效果定义的独立夹具证明可复用性，不实现 Inventory 或战斗功能，不迁移生产 GAS，不更改 GAS 使用 ECS 的方式。现有 GAS 路径只作迁移回归参考，不是任何里程碑的前置条件。本地化、内容包编排、运行期 DLL/内容包分发、远程或热更源与非 Luban 表源不纳入本计划。

## 里程碑

| 计划条目 | 依赖与旧单元 | 产出与通过条件 |
|---|---|---|
| M1 接口评审 | 旧 Unit 1；见[依赖与阻塞](#依赖与阻塞) | 定稿 [D014 数据包接口](../designs/D014-data-pack-and-item-storage.md#数据包接口与合并)，用两类配置验证同一绑定方式，钉定并验证 Unity 依赖。 |
| M2 独立表能力 | 旧 Unit 2–7；依赖 M1 | 实现表注册、合并、查询和最小数据源；用内存源验证单源、多源、废除与失败隔离，再用 Resources 接入真实生成产物。独立测试不得引用 GAS、ECS 或 Demo。File 和 Addressables 仍是 [R006 加载目标](../requirements/R006-data-pack-config.md#加载与工具)，不以最小切片结案。 |
| M3 跨模块配置接入 | 依赖 M2 | 用真实 Luban 产物分别接入物品定义和战斗效果定义。两者共用生成、注册、校验、合并与查询；新增第二类定义只改配置及消费方，替换数据源不改合并层。验收止于消费方拿到正确的只读领域定义，不运行真实战斗。 |
| M4 实现质量与交付验收 | 旧 Unit 8；依赖 M2、M3 | 独立复核架构、扩展性、可读性及手写代码的中文注释，并记录源码位置与结论。保留功能、工具、Windows x64 Mono Player 和字符串键成本证据。IL2CPP 对照已移出本期，不计入通过证据。 |

M2/M3 使用合规新表，不为旧 GAS 表的格式开特例；覆盖源不附同名行类型副本。模板初始化只创建缺失文件；生成后处理按 schema 输出显式行绑定，随行代码编译，不需先加载生成程序集，并检查列、键差异。

每个切片先记录实际改动、源码入口及必要取舍，再执行验收并单独记录结果。M4 的源码审查从注册入口走读到查询，结合 M3 的改动范围验证扩展性；功能自动化通过不代表源码审查通过。

## 依赖与阻塞

- M1 门槛已通过：[D014](../designs/D014-data-pack-and-item-storage.md#配置与数据包) 定稿，[I007](../implementations/I007-luban-runtime-pin.md) 记录版本钉定，[T010](../tests/T010-config-m1-readiness.md) 记录绑定与 UPM 解析结果。交付边界仍以 R006 和本计划为准。
- M2 按「独立程序集 + Memory」先验证注册及表级隔离，再接 Resources 与真实生成行。M3 复用一套生成与注册引导验证两类配置；模板初始化、schema 差异工具与 Demo 演示在 M4 一并验收。
- M4 的 File 与 Addressables 已验证；Addressables `1.22.3` 的真实本地 Catalog、缺地址、失败与句柄释放见 [T017](../tests/T017-config-addressables-source.md)。Windows x64 Mono Player 已运行；IL2CPP 按用户决定取消本期验证，不再列为阻塞条件。正式打包策略另定，不把参考源路径固化成框架协议。独立 Config Demo 未使用固定 ID 的 GAS 宿主。

## 验收追踪

| 证据 | 追踪项 |
|---|---|
| 不引用 GAS、ECS 或 Demo 的 EditMode / 运行时测试：模拟生成行、内存源、分离的 Resources 用例，含空表/缺表、有效与总计数、同级稳定性、逐表失败无污染 | [注册合并](../requirements/R006-data-pack-config.md#ac-r006-01-注册合并) · [废除反转](../requirements/R006-data-pack-config.md#ac-r006-02-废除反转) · [拒绝与诊断](../requirements/R006-data-pack-config.md#ac-r006-03-拒绝与诊断) |
| 模板复制不覆盖、生成入口与引导可编译、schema 差异诊断；Demo Play Mode 多源演示以及无手写加载的代码检查 | [生成与接入](../requirements/R006-data-pack-config.md#ac-r006-04-生成与接入) |
| 记录 Windows x64 Mono Player/Editor 版本、后端、数据规模与实测；保存数字/字符串基线。IL2CPP 留存取消记录，不计入实测 | [平台与成本](../requirements/R006-data-pack-config.md#ac-r006-05-平台与成本) |
| 两类真实生成表的本体与覆盖结果、消费方读取结果、接入第二类配置及替换数据源的改动范围 | [跨模块配置接入](../requirements/R006-data-pack-config.md#ac-r006-06-跨模块配置接入) |
| 独立源码审查记录：架构与提交边界、扩展性、可读性、中文注释；逐项附源码位置及未解决问题 | [实现质量审查](../requirements/R006-data-pack-config.md#ac-r006-07-实现质量审查) |

历史入口：[旧计划][old-plan] · [旧审查及修订沿革](../designs/reviews/DR001-data-pack-and-item-contracts.md)。

[old-plan]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/plans/2026-08-01-001-feat-data-pack-interfaces-plan.md
