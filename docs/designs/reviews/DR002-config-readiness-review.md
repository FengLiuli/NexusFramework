# DR002 配置数据包接口与开工审查

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [当前工具与生成形状](#当前工具与生成形状) | 已完成 | 未发布工作区（基线 `0e085f2`）；已运行 CLI 和临时 .NET 行反序列化验证，不是 Config 验收。 |
| [M1 接口审查发现](#m1-接口审查发现) | 已完成 | 未发布：接口取舍已写入 [D014](../D014-data-pack-and-item-storage.md#配置与数据包)，下文保留原审查发现。 |
| [进入 M2 的条件](#进入-m2-的条件) | 已完成 | 未发布工作区：接口已定稿、Unity 生成行绑定通过、UPM 钉定解析通过，见 [T010](../../tests/T010-config-m1-readiness.md)。 |

## 范围

- `NexusFramework.Config` → 配置与数据包（拟建）。

审查当前工作区的 [P001](../../plans/P001-data-pack-delivery.md)、[R006](../../requirements/R006-data-pack-config.md) 与 [D014 的配置设计](../D014-data-pack-and-item-storage.md#配置与数据包)。**P001 的方向可继续，当前只进入 M1 收口，不直接进入 M2。** 两类真实生成夹具用于验证不同领域复用同一流程；生产 GAS、ECS、Inventory 与内容包编排均不是开工前置。[DR001](DR001-data-pack-and-item-contracts.md) 保留历史基准，本次不将其勾选视为当前证据。

## 当前工具与生成形状

环境：Windows，仓库 CLI `5.1.0+df34215d2e22035073d1af83d44e3ac0744dc3b3`，.NET SDK `10.0.300`。Unity 工程声明版本为 `2022.3.62f2c1`；原审查使用本地 `Library/ScriptAssemblies/Luban.Runtime.dll` 在 .NET 10 验证生成行，未运行 Unity。原审查时 manifest 为裸 URL，lock 记录 `061314200e2f03307c4d90b448e1de7b85431905`。后续 Unity 验证与钉定进度另见 [T010](../../tests/T010-config-m1-readiness.md)。

| 检查 | 实际结果 | 对设计的影响 |
|---|---|---|
| `string ID`，`mode="map" index="ID"`，`string#ref=TbItem` | 生成成功。表类生成字符串字典；行 JSON 保留 `ID`、`is_void`、`item_key`，CLR 为 `ID`、`IsVoid`、`ItemKey`。直接调用 `DeserializeEffect` 可以读出引用键，`ItemKey_Ref` 仍为 `null`。 | 字符串索引不是阻塞项。Config 不依赖生成表的索引或 `ResolveRef()`；JSON 列名不能用 CLR 字段名猜测。 |
| 同名 `TbItem` 增加 `lean` variant，显式选中 | 生成成功；`tbitem.json` 选用 `price` 列，生成表改存 `LeanItem`，不是叠加原 schema。 | 不用 variant 表达 DLC/mod 覆盖；变体不能作为数据包的 schema 兼容证明。 |
| 覆盖源独立生成：改 `damage` 为 `7`，`TbItem` 输入 `[]` | 保留 `#ref` 时，日志记录缺失 `core:item.tonic`，但进程仍返回 `0`、结构化结果为 `ok: true`，并输出覆盖行。改用普通 `string` 则生成相同形状的覆盖行，未触发该引用错误。 | 独立包是否能引用本体行应由合并后视图判断。生成流水线不能将 CLI 退出码或 `ok` 当作引用完整性证明。 |
| 回退：`mode="list"`，不声明 `index` | 作为 `#ref` 的目标表时返回 `error.validator.ref.list_need_index`；改为普通字符串引用后生成成功，仍输出相同形状的行数组。 | 回退是「行 JSON + Config 字典 + 合并后引用」，不是保留生成器的 `#ref` 解析。 |
| 使用真实生成行直接反序列化 | 缺必填 `is_void` 抛出 `Luban.SerializationException`；增加未声明的 `extra` 列仍反序列化成功；`readonly List<string>` 字段仍可 `Add`。 | 行反序列化不能替代严格结构校验；不暴露可变字典也不等于生成行深度只读。 |

复验口径：在临时工程中以 XML 声明 `Item(ID:string, is_void:bool, stack_limit:int, aliases:list,string)` 和 `Effect(ID:string, is_void:bool, item_key:string#ref=TbItem, damage:int)`，用 `Data` 内的 JSON 文件做两个表的输入。输入各一行：`core:item.tonic`（上限 `12`、别名 `tonic`）和 `core:effect.probe`（引用前者、伤害 `3`），均不废除。以仓库 `Luban.dll` 运行 `--conf <temp>/luban.conf -t client -c cs-simple-json -d json -x outputCodeDir=<temp>/code -x outputDataDir=<temp>/data --errorFormat json`；分别变更 variant、引用及索引如上。将生成的 `.cs` 与本地 `Luban.Runtime.dll` 放入临时 .NET 项目，直接调用行的 `Deserialize*` 并检查结果；不构造 `cfgprobe.Tables`。临时文件未入库。

## M1 接口审查发现

| 优先级与发现 | 会出现的歧义或失败 | 建议落点 |
|---|---|---|
| **阻塞：包身份、优先级与提交边界**（[R006 注册规则](../../requirements/R006-data-pack-config.md#注册合并与查询)、[D014 注册接口](../D014-data-pack-and-item-storage.md#数据包接口与合并)） | 当优先级 `20` 的包所有表失败，修正后能否同 ID 重试、随后能否注册优先级 `15` 的包、其他包能否使用该命名空间，现有文字无法判定。公开 `RegisterTable` 也没有说明如何通过同一套包登记。已有外国命名空间但目标行从未存在，须明确是拒绝还是允许代为新增。 | 首切片只保留公开的逐包入口，表级提交为内部步骤。建议通过包级检查后登记身份与优先级，逐表独立提交；包级拒绝不改状态。建议外部命名空间只能覆盖该表中已有行（含废除行）。在 D014 确认全表失败、部分成功、空包、同 ID 重试和未知/已登记命名空间的例子，再固化测试。 |
| **阻塞：结构事实从哪里来**（[R006 表约定](../../requirements/R006-data-pack-config.md#行键与表约定)、[D014 反射路径](../D014-data-pack-and-item-storage.md#数据包接口与合并)） | CLR `IsVoid` 与 JSON `is_void` 不同；额外列不会由 `Deserialize*` 拒绝，反射会看到派生的 `_Ref` 等成员，而纯数据 `[]` 本身没有列或类型信息。仅靠反射和反序列化无法证明符合结构要求。 | 优先用最小真实产物比较两条路径：从 schema 随生成声明给出明确的 JSON 列契约并绑定行解码，或固定生成约定并显式提供列映射。确认必填/可空规则与字段诊断；纯数据 `[]` 使用已注册表的 schema，不把它当作覆盖源列结构已验证。M1 只验证支撑最小切片的形状，不提前扩展完整生成器。 |
| **阻塞：只读承诺的边界**（[R006 查询](../../requirements/R006-data-pack-config.md#注册合并与查询)、[D014 `ITableReader`](../D014-data-pack-and-item-storage.md#数据包接口与合并)） | 读到生成行后仍可改集合或 `_Ref` 字段；若读者拿到存储对象，其他读者可观察这些改动。 | 定义「只读」是否只约束表容器，还是也保护已发布的行内容；同步确认枚举遇到后续注册时的视图/缓冲语义。首个业务夹具自身用只读领域定义，不以它证明所有生成行都不可变。 |
| **交付前：Addressables 装载时序**（[R006 加载目标](../../requirements/R006-data-pack-config.md#加载与工具)、[D014 数据源接口](../D014-data-pack-and-item-storage.md#数据包接口与合并)） | `Load` 是同步的，而 Addressables 的读取与释放需要明确生命周期；若到收尾才考虑，可能为支持一个源反改注册路径。 | 在 M1 确认边界；首选宿主先异步预取，再把已就绪的源交给同步注册，验证缺资源/失败/释放。Memory/Resources 切片不等待 Addressables 实现，也不取消其交付门槛。 |

## 进入 M2 的条件

- 接口已在 D014 定稿，真实生成行的选定绑定方式已在 Unity Editor 验证。Core 的 [`Architecture.Initialize`](../../../Assets/NexusFramework/FrameworkArchitecture.cs) 已按 `RegisterComponents` → 冻结与初始化 → `OnInit` 顺序处理 Model；独立宿主复用该入口，不改 Core 或 GAS。固定架构 ID `1` 留到对应 Demo 接入时核对。
- Manifest 已按原 lock hash 钉定；[T010 的 UPM 重新解析](../../tests/T010-config-m1-readiness.md#upm-解析) 已通过，版本未变。Editor 绑定仍不代替 IL2CPP 验收。
- M2 的首切片限定为独立程序集、`TableModel` 与 Memory 源，用少量用例证实包级拒绝、表级提交和失败隔离，再接 Resources 与真实产物。不提前实现 Inventory、Demo 或生产 GAS 接入。实际变更先写实现记录，再执行对应验收并单独记录；M4 的交付范围不因最小切片缩小。
