# P005 Content 缺陷修复、宿主重构与扩展规划

状态：待实施。范围：`Assets/NexusFramework.Content`、关联 EditMode 测试及本地参考宿主。承接 [P004](P004-known-issues-closure.md) 的内容工作线，以 [B001](../brainstorms/B001-content-pack-model.md)、[D014](../designs/D014-data-pack-and-item-storage.md)、[R009](../requirements/R009-localization.md)、[R010](../requirements/R010-localization-for-config.md) 为现行依据。本计划不代表 R008 已正式定稿、SDK 已发行或 Unity 新回归已通过。

## 1. 交付目标与边界

交付一个可在 Unity 项目中复用的本地宿主样例：用 `core`、一个 DLC 和一个补丁包验证真实服务、文件资源、多份配置、不同来源的多张译表、最终引用解析、失败清理和重新启动。用同一条链路决定哪些代码应提取为公共能力，而不是先建一套 `ContentManager`。

- 保留 `Sdk → 清单与契约`、`ContentPacks → 预检与调度`、`Config → 行合并`、`Localization → 文本覆盖与查询` 的分工。Config 与 Localization 可单独使用；第三方代码不必引用 Config 行类型才能引用 SDK。
- 保持 `LocalPackRuntime` 单宿主线程、整批启动/停止、既有阶段顺序和逆序释放。它提供补偿机制，不承诺业务事务隔离；宿主负责隔离未发布批次及撤销外部副作用。
- 不改变 Config 的来源唯一性、优先级规则或表级提交；不改变 `ReplaceSource` 的整来源单语言替换语义；不把同一个来源伪装成多个包 ID。
- 本期不做热切换、远程分发、目录自动发现、运行期 DLL 加载、新版 SDK 发行或通用资源管理器。生产参考的含义是具备可运行、可故障注入的组合，不是可直接承载任意项目的公共 API。

| 里程碑 | 优先级 | 交付物 | 退出条件 |
|---|---|---|---|
| M1 本地化缺陷修复 | P0，独立交付 | 最小修复及针对性测试 | 缺失格式键原样回退、记录缺失，已命中模板行为不变 |
| M2 宿主批次与跨模块契约 | P1 | 本地参考宿主、真实 Config/Localization/Core 联验 | 多 Part、服务与资源无须改动 SDK 即可运行；失败批次不对外可见 |
| M3 交付验证与定向整理 | P1 | 安装矩阵、验收记录、多来源性能基线 | 三类安装覆盖且与历史结果分开；性能优化有数据依据 |
| M4 有条件扩展 | P2，不阻断前三阶段 | 根据实测单独立项 | 每项满足触发条件，并有独立兼容与验收方案 |

## 2. M1：修复已确认的 `Format` 回退

位置：[LocalizationCatalog.cs](../../Assets/NexusFramework.Content/Localization/LocalizationCatalog.cs)、[LocalizationCatalogTests.cs](../../Assets/Tests/Localization/LocalizationCatalogTests.cs)。现行 `Format` 调用 `string.Format(Get(key), args)`，把缺失时返回的键当成模板；源码探针已复现 `{0}` 被替换和 `{name}` 抛 `FormatException`。这两个键在当前规则下合法，不应靠收紧键规则规避。

1. `Format` 先查找；命中才执行 `string.Format`。未命中按 `Get` 的规则记录 `(key, Language)` 并原样返回。让 `Get` 与 `Format` 共用缺失记录路径，但不改变 `TryGet`、`Has`、`TryResolve` 的无记录查询语义。
2. 补测试：普通缺失键、带 `{0}` / `{name}` 的缺失键、重复调用后 `DrainMissing` 去重、回退语言命中后的正常格式化。真实翻译模板不合法时仍保持 .NET 格式化异常；不吞错误，也不改变格式区域性。
3. 先看新测试在旧实现失败，再跑 Localization EditMode 全夹具。此批不夹带命名风格或索引重构。

## 3. M2：建立参考宿主与批次边界

**首选落点是现有 [LocalPackIntegrationTests](../../Assets/Tests/ContentPacks/LocalPackIntegrationTests.cs)**：先用真实框架入口替换仅支持单 Part 的测试宿主，再把已验证、非测试专用的组装代码放到现有 Demo 所属程序集，做成可运行的参考入口。共用同一宿主实现时，保持依赖单向，测试不要让运行时程序集反向引用测试程序集。仅 Demo 能复用的代码留在 Demo；两处真实调用方出现相同需求后，再考虑移入可选集成程序集。

### M2.1 生命周期、服务及可见性

`LocalPackRuntime` 的 `ActivePackIds` 只有所有步骤成功后才发布，但 `Apply` 期间业务系统能否观察到部分状态取决于宿主。由宿主建立私有待发布批次，向其他系统仅暴露已提交的会话。批次拥有一个独立 `Architecture`、`TableModel`、`LocalizationCatalog` 和资源宿主；业务在运行期间取得只读表与文本查询，不持有域外全局缓存。语言选择作为宿主偏好传给新目录；旧目录的订阅按批次释放。

| 时点 | 实施要求 |
|---|---|
| 启动前 | 宿主校验本地逻辑键的绑定与必需服务策略；只检查已启用来源。保持 `Prepare` 无副作用，实际修改只在已由 Runtime 入栈的操作中发生。避免事先注册服务、开文件或把待发布实例挂到全局。 |
| `RegisterService` | 接受 Plan 裁决后的服务描述或工厂，不提前初始化 `Architecture`。真实样例使用既有 Core 注册入口：可替换服务只有赢家进入合适的契约；可扩展服务由项目已有或样例自己的聚合组件保存，不能多次向同一个 IOC 契约写入。 |
| `Mount/Resource` 后 | 在首个业务 `Data`、`Text` 或 `Resolve` 步初始化批次 `Architecture`；没有任何业务步的空集合不创建架构。通过 `RegisterComponents` 安装已选服务，然后走既有冻结及初始化，不向已冻结容器补注册。架构清理归这一步的操作所有，确保它在反向释放时先于文件关闭；即使初始化半途失败也有清理所有者。 |
| `Mount/Data`、`Mount/Text` | 数据与文本按下节映射，任何结构失败转为步骤异常。挂接期间只能通过私有批次使用资源、表和目录。资料未齐前，组件 `Init` 只建立自身结构，不解析跨包表、文本或业务引用。 |
| `Resolve`、`Start` | `Resolve` 只读取合并后的最终视图。失败阻断后续启动。`Start` 中的注册或订阅必须可撤销；不会随 `Dispose` 恢复的外部副作用不得提前执行。首次对外发布放在 `Runtime.Start` 成功返回之后，发布动作保持为宿主本地引用更新，不在里面调用用户代码。 |
| `Stop`、回滚 | 停机前先撤销外部可见引用，再逆序释放；引用只在有效会话内借用，调用方不得在停止后缓存使用。配置不逐包反注册，通过丢弃整批架构清除。任何清理异常进入 `Faulted`，继续清理剩余操作，报告根因及清理失败；不复用该 Runtime 和宿主，也不声称外部副作用已恢复。 |

依据：[LocalPackRuntime](../../Assets/NexusFramework.Content/ContentPacks/LocalPackRuntime.cs)、[ILocalPackHost](../../Assets/NexusFramework.Content/Sdk/ILocalPackHost.cs)、[FrameworkArchitecture](../../Assets/NexusFramework/FrameworkArchitecture.cs)。保持 `LocalResourceHost` 只拦截资源步骤：当前是宿主控制目录下的只读借用流，共享游标、由挂接操作关闭。样例集中读取所需数据，不把借用流包装成独立所有权，也不把本地路径校验当成不可信 Mod 的沙箱。

### M2.2 多个 Data Part：一个包，一次 Config 登记

现状：[LocalPackPlan](../../Assets/NexusFramework.Content/ContentPacks/LocalPackPlan.cs) 为每个 Part 生成步骤，而 [TableModel](../../Assets/NexusFramework.Config/TableModel.cs) 只接受一次相同 `DataPackId` 的来源登记。不是二者单独的缺陷；照搬测试里逐 Part 登记，在第二份数据触发 `AlreadyRegistered`。

- 宿主按包和 `Part.Key` 解析候选数据；为每个启用包组装一个包含所有表声明的 `DataPackEntry` 和一个逻辑数据源，优先用既有源从样例本地数据验证。首个 Data 步收拢该包数据并一次登记，后续 Data 步不重复提交。所有表声明已知时，提交前拒绝跨 Part 的同名表、缺绑定和表归属歧义，并保留 `PackId / PartKey / TableName` 的定位信息。动态行错误仍由 Config 校验，不复制校验器。
- 检查 `Accepted` 和每张表的状态，拒绝或任一失败表都中止启动。Config 可能已经提交其他表；隔离架构整体销毁后才能保证失败结果不对外可见。
- 回归：同包两份 Data Part 各有一张表，登记成功且只有一个来源；补丁按优先级覆盖可追溯；第二张表失败时，第一张表即使已提交也不会成为公开结果，同 ID 修正后可重新启动。必要时注入同级互相依赖包，验证聚合不改变计划顺序。

### M2.3 多个 Text Part：独立表身份，保留来源

`ReplaceSource` 用于更换某来源某语言的全部贡献，不能逐 Part 调用。参考宿主通过 `ReplaceTable`，或由 [WideTableAdapter](../../Assets/NexusFramework.Content/Integrations/LocalizationForConfig/WideTableAdapter.cs) 间接提交；用 `${packId}:${partKey}` 作为确定的表身份，例如 `mod.patch:mod.ui`。撤销用同一身份 `RemoveTable`，整批丢弃时由批次清理兜底。

- 首切保留每个 Text Part 的单一 `TargetPackId`。一张宽表服务多个目标时，宿主按完整键的目标前缀切成各 Part 独占的行集，再注册独立表，禁止静默忽略未被任何目标覆盖的行。不扩展 SDK 字段。译表输入必须能归因到声明来源，不能把同一份全局合并译表作为多个来源各自的贡献重复提交。
- 数据全部挂接后绑定目标有效行视图。非法目标、重复文本键或不合法列映射拒绝注册；孤儿键、待校验目标只报告，不阻断启动。保留 `WideTableResult` 以便按 Part 汇总，必需引用是否存在由 `Resolve` 决定，不混淆两类失败。
- 回归：同包两张同语言异键表同时可查且来源、表身份均正确；同来源兄弟表冲突时保留旧贡献；撤销 A 不影响 B；跨来源重叠遵守优先级；单语言空值按现行规则回退。启用 `core`、DLC 与补丁后解析成功，停止并仅启用 `core` 时，不残留 DLC 或补丁文本。

### M2.4 一条真实链路，不用桩替换关键边界

使用实际 `Architecture`、`TableModel`、`LocalizationCatalog` 和可选 `WideTableAdapter`，文件示例可沿用 `Potion.txt`。至少包含一个真实可替换的 Core 服务契约、一个具有真实初始化及退订记录的业务组件、两份配置 Part、两张译表和一次跨表到文本的引用解析。断言最终查询值、`TextHit` 来源、服务实际实例、文件句柄、旧架构关闭、事件退订和清理顺序，而不只断言 `PackReport.Success`。

| 场景 | 可观察结果 |
|---|---|
| 成功 → `Stop` → 仅 `core` 重启 | 新批次不复用旧状态；配置与文本回到底层；无旧服务、回调或资源句柄。 |
| 预检失败、资源冲突或文件缺失 | 未进入后续业务步骤；冲突双方可定位；成功挂接的文件可以重新独占打开。 |
| Core 初始化失败、第二张配置表失败、译表冲突 | 当前批次从未发布；失效步骤也清理；修正后允许同 ID 重试（清理成功时）。 |
| `Resolve` 缺必需引用、`Start` 半途失败 | 后续启动不执行；已发生的订阅撤销；应用层从未拿到该会话。 |
| `Dispose` 抛异常 | 清理继续；返回原错误与清理错误（如均存在）；`Faulted` 可观察、拒绝复用。 |

## 4. M3：验证发行边界并以实测决定重构

- **程序集与兼容。** 测主仓库 Assets/EditMode；另以 Unity 2022.3 干净 UPM 宿主分别安装 Core + Content、Core + Content + Config。前者不生成可选 Config 适配程序集或其测试引用，且能直用 Localization、启停 ContentPacks；后者验证 `NF_CONFIG_AVAILABLE` 和真实宽表链路。补一次 Player 构建/运行冒烟，按实际后端和平台记账，不以 Editor 代替。未通过的矩阵单元注明阻塞，不写「支持所有平台」。
- **标识规则。** 用一个测试矩阵比较 SDK、Config、Localization 对合法点分、`core`、长度 64/65、连续分隔符、大小写、非法字符等的接受结果；行键一致性另以 Config 与 Localization 对照。不要让底层库为共享校验而反向引用编排器。只修实际歧义或漂移；命名和 `region` 整理限于改动涉及的职责，不做全包改名。
- **性能。** 保留 [T025](../tests/T025-p004-binding-cue-bridge.md) 单表 10 万键 × 8 语言作为对照；另外固定总键数，测 1、10、50 来源逐表启动，对照互斥键、高覆盖率、稀疏语言、重载单表和禁用目标。分别记录编排总耗时、目录构建/替换、峰值分配、常驻内存和直接命中；区分输入数据占用，报告 Unity 版本、平台、冷/热样本及重复次数。R009 的 200 ms / 30 MB / 100 ns 是原单表验收参考，不直接套作多包整批预算。以真实项目冷启动和内存预算判定是否进入 M4。
- **交付记录。** 新增测试先随各步实现，里程碑闭合后统一运行 ContentPacks、Localization、LocalizationForConfig，以及受影响的 Core/Config 回归；记录基线提交、执行方式、断言、失败项与日志。区分源码探针、Editor、Player 和干净 UPM。P005 结项时更新现行需求/验收索引，但不把新结果混入 T025 历史数据。

## 5. M4：有证据才做的扩展

| 扩展 | 开工条件 | 实施方向与验收 |
|---|---|---|
| 本地化批量发布 | 真实多来源启动中，重复 `Publish` 已超预算且剖析确认是主因 | 先验证同批注册一次构建、失败不改可见视图；单表替换确有需求时再考虑按受影响语言重建。对照顺序、覆盖、禁用和 `TextHit` 结果，不先替换 `RowIndex`。 |
| SDK 多目标 Text Part | 有真实译表无法用宿主分片满足需求，或分片明显增加成本 | 在 R008 决定目标集合及迁移，验证旧单目标语义、部分目标未启用的规则、所有文本键归属与旧清单兼容。先定语义再改序列化或版本协议。 |
| 资源服务与 Addressables | 本地借用流在真实资产规模或多消费者需求下不够，或确有 Catalog 使用场景 | 先定句柄所有权、独立读取、失败清理及线程模型；验证资源先挂接、关闭前释放引用。Config 的 Addressables 表源不能当成资源包管理器。 |
| 跨项目公共宿主适配 | 至少两个真实项目重复同一组装逻辑，且已有宿主 API 无法表达 | 从参考实现抽取最小共性，留业务规则在调用方。默认不向 `LocalPackRuntime` 加钩子；确需改契约时增加无依赖安装与兼容回归。 |
| SDK 与正式分发 | R008 契约、最小宿主样例及兼容矩阵已定稿 | 分开管理 UPM 包版本和 `SdkVersion`，交付契约快照、样例与版本策略，并用干净工程验收。远程分发、动态代码或热切换单独立项。 |

## 6. 变更提交边界与回退方案

实施次序为 **M1 缺陷修复 → M2.1 宿主生命周期 → M2.2/M2.3 数据与文本组装 → M2.4 真实链路 → M3 交付验收**。M1 可独立合入；M2 先在参考宿主验证，不改现有默认启动路径。M2 回退时可移除样例入口和集成实现，保留 M1；若必须改动既有 Runtime/SDK 签名才能完成，应先提交具体反例和兼容影响，不把它混在缺陷修复中。M4 不影响 P005 签收。

**P005 完成定义：** M1–M3 的验收有可复核记录；真实链路可完成启用、覆盖、解析、失败清理和重启；原有独立安装路径不回归；未做的扩展和未覆盖的平台明确列为未交付。
