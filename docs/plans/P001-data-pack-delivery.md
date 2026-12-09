# P001 配置数据包交付计划

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [GAS 复用基线](#里程碑) | 未开始 | 已定位生产注入和读取入口；需用现有接口验证，无须等待 Config 实现。 |
| [修订接口的计划条目](#里程碑) | 正在进行 | 继承 `core-v2.0.0` [旧计划][old-plan] Unit 1；[旧审查](../designs/reviews/DR001-data-pack-and-item-contracts.md)已给修订建议，新契约未确认。 |
| [最小实现的计划条目](#里程碑) | 正在进行 | 继承 `core-v2.0.0` [旧计划][old-plan] Unit 2–7，按 [R006](../requirements/R006-data-pack-config.md) 修正数据源及多源演示。 |
| [验证与收尾的计划条目](#里程碑) | 正在进行 | 继承 `core-v2.0.0` [旧计划][old-plan] Unit 8；验收引用已建，证据尚无。 |
| 实施执行：前置落实、接口落地与最小实现 | 未开始 | 未授权开工，未建 Config 源码入口。 |
| 验收执行：测试、Demo 与构建验证 | 未开始 | 未授权开工，无 Config 实现可验收。 |

## 总目标与完成条件

本计划替代未开工的 [2026-08-01-001][old-plan]，记录推进顺序与进入条件，**不表示已经排期、分配或批准开工**。目标是先验证生产 GAS 现有注入点，再交付独立表能力，最后用真实生成表驱动同一个 GAS 效果请求，验证通用配置来源可替换。独立多源测试与真实 GAS 接入都须按 R006 留存证据；最小切片通过不等于全量交付。

首期只接入一个瞬时效果，不迁移全部 GAS 表，不删除旧加载器或缓存，不改已运行战斗的配置语义。Inventory、本地化、内容包编排、运行期 DLL/内容包分发、远程/热更源与非 Luban 表源不纳入本计划。

## 里程碑

| 计划条目 | 依赖与旧单元 | 产出与通过条件 |
|---|---|---|
| M0 验证 GAS 复用 | 不依赖 Config；以当前未发布工作区的生产 `GASArchitecture` 为基线 | 用测试宿主和现有 `RegisterEffect`、`RequestApplyEffect` 验证同一 ID 先消费 A、再消费 B；断言回执、属性发布时点和 HP 变化，不改生产代码。记录哪些入口已经够用；若有失败，先定位到具体环节，不把失败直接归为缺接口。 |
| M1 修订接口 | 旧 Unit 1；结合 M0 证据与[开工门槛](#依赖与阻塞) | 以 [D014 数据包接口](../designs/D014-data-pack-and-item-storage.md#数据包接口与合并)为评审稿。确认字符串键、按包数据源、注册顺序、表级拒绝/包级聚合、查询与引用诊断，以及独立 asmdef 和 Core/GAS 边界。未证实现有入口不足前，不新增 GAS 配置接口。Unity 编译通过、接口评审确认后进入 M2。 |
| M2 独立表能力 | 旧 Unit 2–7；依赖 M1 | 实现 `TableModel`、合并、内存和 Resources 源；验证单包和本体/DLC/mod 静态多源，纯数据覆盖复用本体行类型。用真实新表串起模板、gen、编译后引导及 Demo，验证覆盖、废除和诊断；现有 GAS 路径仍能独立工作。File/Addressables 仍是 [R006 加载目标](../requirements/R006-data-pack-config.md#加载与工具)。 |
| M3 接入真实 GAS 效果 | 依赖 M0、M2 | 用合规的 Luban 效果表和高优先级整行覆盖，分别启动仅本体与叠加覆盖的宿主。从 Config 合并视图取值，经宿主映射后调用 M0 的同一生产入口，证明同一效果键随输入改变而在发布后产生不同 HP 变化。此步不以 C# Demo 或两组手填配置代替。 |
| M4 验收与收尾 | 旧 Unit 8；依赖 M2、M3 | 保存独立零 GAS/Demo 测试、Demo Play Mode、真实 GAS 接入及工具证据；记录 Mono/IL2CPP 和字符串键成本，逐项列出交付及未交付内容。按仓库规范，切片实现先记录实际改动与源码入口，再执行相应验收并单独留存结果。 |

M2 可用内存源先验证表语义，再用 Resources 验证生成产物。M2/M3 使用合规新表，不为旧 GAS 表的数字键或缺失废除列开兼容特例；覆盖源不附同名行类型副本。模板初始化只创建缺失文件；依赖 CLR 类型发现的生成后处理应等 Unity 编译行代码后再执行，并检查列、键差异。

M3 在宿主的组件注册阶段装配 Config Model，在 GAS 初始化完成前完成表合并与领域配置填充；优先复用现有 `RegisterEffect`，不改 GAS 基类。M0 的同 ID 重注册只用于验证请求从哪读取配置，不是 M3 的热换承诺。

## 依赖与阻塞

- M0 不依赖 Luban 或专用 Config 包。记录当前工作区基线及依赖版本，不把未发布的 Core/ECS/GAS 行为归到已发布版本。
- M1–M2 复核 [D014 的开工门槛](../designs/D014-data-pack-and-item-storage.md#数据包开工门槛)：确认 Luban Unity 依赖 commit 与生成形状；验证 `string` index、ref 与回退路线。Demo 架构 ID `1` 的旧建议在 Demo 接入前按实际宿主构造路径复核，不阻塞 M0。D014 仍是接口草案，GAS 首个接入及验收边界以 R006 和本计划为准。
- M1 还要确认逐包优先级检查、表级原语与诊断签名、枚举方式；表名/程序集命名映射与正式打包策略仍未定，若只用夹具不把参考路径固化成框架协议。
- A1/零分配分组索引是物品相关条件，不是 Config 前置。File、Addressables 或平台结果未落实时，R006 对应范围不得标为已交付。

## 验收追踪

| 证据 | 追踪项 |
|---|---|
| 零 GAS/Demo 的 EditMode / 运行时测试：模拟生成行、内存源、分离的 Resources 用例，含空表/缺表、有效与总计数、同级稳定性、逐表失败无污染 | [注册合并](../requirements/R006-data-pack-config.md#ac-r006-01-注册合并) · [废除反转](../requirements/R006-data-pack-config.md#ac-r006-02-废除反转) · [拒绝与诊断](../requirements/R006-data-pack-config.md#ac-r006-03-拒绝与诊断) |
| 模板复制不覆盖、生成入口与引导可编译、schema 差异诊断；Demo Play Mode 多源演示以及无手写加载的代码检查 | [生成与接入](../requirements/R006-data-pack-config.md#ac-r006-04-生成与接入) |
| 记录 Player/Editor 版本、后端、数据规模与实测；保存 Mono/IL2CPP 对照、反射保留检查与数字/字符串基线 | [平台与成本](../requirements/R006-data-pack-config.md#ac-r006-05-平台与成本) |
| M0 的生产请求复用记录与 M3 的真实表接入记录分别留存；以成功回执、发布后 HP、注册来源和合并值证明实际配置路径。现有 [T008](../tests/T008-developer-guides.md) 的战斗与参数分项不代替这两项。 | [GAS 生产路径接入](../requirements/R006-data-pack-config.md#ac-r006-06-gas-生产路径接入) |

历史入口：[旧计划][old-plan] · [旧审查及修订沿革](../designs/reviews/DR001-data-pack-and-item-contracts.md)。

[old-plan]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/plans/2026-08-01-001-feat-data-pack-interfaces-plan.md
