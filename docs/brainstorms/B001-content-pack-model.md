# B001 内容包模型与交付边界

## 内容清单

最后编辑版本：2.0.0

| 内容 | 状态 | 依据 |
|---|---|---|
| [品类、分发和注册单位](#历史讨论结论) | 已完成 | 确认基准：`core-v2.0.0` [内容包 Kickoff][kickoff] C1–C3、C8；是历史讨论结论。 |
| [SDK、服务分类与能力库边界](#契约与编排) | 已完成 | 确认基准：`core-v2.0.0` [内容包 Kickoff][kickoff] C4–C6、C9–C10；不代表 Core 已有带来源的服务裁决。 |
| [翻译组织方式](#翻译为什么独立) | 已完成 | 确认基准：`core-v2.0.0` [内容包 Kickoff][kickoff] C7；分链方向已讨论，不包含分表覆盖裁决。 |
| [待 R008 落文的决策](#未决与-r008) | 正在进行 | R008 尚未单独成文；下文记录本地编排和最小 SDK 候选切片，不代表完整分发方案。 |

## 讨论背景与选项

把本体、DLC、mod 做成同构内容时，「给玩家下载安装什么」「可单独开关什么」「内容属于哪一类」「代码如何进入进程」是四个不同问题。曾考虑按代码/数据二分、把翻译并入资产三分、或把四类各自当成独立分发包。按品类拆下载包会割裂一个 DLC；把翻译并入资产则没有清楚表达为别的包提供文本的关系。Steam Workshop、Unreal 等例子说明分发单元可以混合品类；Minecraft 命名空间与 RimWorld 可选翻译包提供了键空间和翻译目标的参照，原比较见[历史快照][kickoff]。

## 历史讨论结论

| 维度 | 历史取舍 |
|---|---|
| 内容品类 | 程序、数据、资源、本地化是内容包内四类可选能力，不是四种互斥的发行形态。 |
| 分发单元 | Bundle（目录、zip、Workshop item）按 `bundleId` 分发/更新，可含 1..N 个内容包，共享一组程序集；可以只启用兼容补丁而不启用同 Bundle 的其他包。 |
| 注册、启用单位 | 每个内容包独立 `packId`、清单、优先级和启用状态；子包继承所属内容包的优先级，Bundle 不参与排序。禁用包表示不注册/合并，不意味着卸载同 Bundle 的程序集。 |
| 本体 | `core` 是最低优先级（历史取值 `Base = 0`）的内容包，走同一套加载/注册路径；框架库提供机制，不是本体内容包。其他包应有各自默认语言文本或回退原键，不开本体特判。 |

三条交付通道与品类正交：A 纯数据（不随包交付代码，由宿主注册），B 编译期（随游戏构建、全平台候选），C 运行期（桌面 Mono 代码 mod 候选）。运行时加载新程序集不是 IL2CPP 的承诺；历史讨论的能力界限也不等于已验证的平台矩阵。Luban 行类型不靠每个包复制一份同名生成代码；对宿主已知表提交行 JSON，编译期的新表类型与运行期扩核心表是不同路径，技术基准见 [B002](B002-config-and-item-boundaries.md#多源验证如何改变取舍) 和 [R006](../requirements/R006-data-pack-config.md)。

## 契约与编排

- SDK 契约包在四元组之外，是发版产物（DLL 快照、模板及工具），不是运行时编排程序集；提供接口、稳定查询、只读值、事件和约定，不打包具体 Luban 行类型。兼容范围独立声明并在注册时校验，破坏性签名/语义变更升主版本并留过渡期；最终纳入类型待定。
- 程序包是 NF 组件行为注入，不等同于「带 DLL」。历史分类为可覆盖（高优先级胜、同级冲突拒绝并诊断）、可扩展（保留多个、按优先级协调）、核心保留（不得替换）。计划复用 Core IOC，而不是另建程序包能力库；现有 IOC 不等于已实现上述政策。
- 来源标识、优先级、诊断等共享词汇放在能力库可依赖的下层，具体原语位置和命名待 R008；Config、Assets、Localization 各自维护合并/解析机制，Inventory、GAS 是消费者。`ContentPacks` 作为可选编排层决定发现、调用顺序和裁决，不替代合并、索引、事件或加载器。产品拟随游戏启用编排，不改变无编排模式可用的边界。
- 历史设想按「发现和依赖检查 → 加载（程序集按 Bundle）→ 按优先级注册 → 在合并视图解析引用 → 服务启动并汇总失败」分阶段；注册中抢读尚未就绪的服务或表属于时序问题。这是分阶段方向，暂不是接口或错误协议。

## 翻译为什么独立

翻译来源和文字所属目标可以不同，故保留独立本地化子包，而不是全局翻译表或跟随资源所有权。曾比较按语言和按目标分组；旧结论按精确目标（可含多个 target）组织子包，每子包以宽表容纳多语言。增加一个目标比增加一个语言更常见，按目标可加一个文件而不改所有语言文件；启停仍分别考虑来源与目标。具体行为见 [R009](../requirements/R009-localization.md#查找与语言状态) 与 [R010](../requirements/R010-localization-for-config.md#宽表输入与注册结果)，不在本讨论重复定义。

## 未决与 R008

**R008（内容包编排与契约）尚无独立需求文档。** 以下是 IS004 本地候选范围，不把历史讨论全部提升为承诺。

### 候选 R008：本地编排与最小 SDK

- [Content 包](../../Assets/NexusFramework.Content/package.json) `com.nexusframework.content@0.1.0-pre.1` 仅依赖 `com.nexusframework.core@2.1.3-pre.1`，包含 SDK、编排器、本地化与可选的 [Config 宽表适配](../requirements/R010-localization-for-config.md)。包版本与 SDK 兼容版本独立。
- `Assets/NexusFramework.Content/Sdk` 提供只读 `BundleManifest`、`PackManifest`、`Dependency`、`VersionRange`、`ContentPart` 和宿主契约。`Assets/NexusFramework.Content/ContentPacks` 只依赖 SDK，二者不自动引用。发现由宿主传入本地清单对象与启用 ID 集，不扫描目录、下载或装载 DLL。版本是三段非负整数，区间左闭右开，当前 SDK `1.0.0`。标识按 Ordinal，除本体 ID `core` 外，使用 2 段以上点分小写字母、数字、下划线或连字符（总长 ≤64）；服务键、子包键也必须有命名空间。构造时拒绝非法结构、重复声明；清单目录中 Bundle ID、包 ID 各自全局唯一。
- `LocalPackRuntime.Start` 单线程整批预检，只有至少一个包启用的 Bundle 视为活动；Bundle 依赖检查活动性、版本与环，不参与注册排序。包依赖也必须显式启用，不隐式拉起同 Bundle 的其他包。禁用项跳过兼容性、依赖与服务检查。`core` 优先级 0，其他包正数；从低到高，同级按拓扑就绪队列中 ID 升序，拒绝依赖更高优先级，避免违反 D014。变更集合需先 `Stop`。
- 服务政策由宿主白名单决定，未知或保留服务禁止声明；可覆盖服务最高优先级独占，任一层同级竞争拒绝并列明来源；可扩展服务全部保留。`ILocalPackHost.Prepare` 无副作用，按来源和逻辑键返回 `IPackOperation`。先注册裁决后的服务，再按资源→数据→文本分轮挂接，每轮按包序及包内声明序，再统一 `Resolve`，最后逐包 `Start`。文本精确目标包必须启用，来源不变。服务实际注册、资源句柄、表合并、文本覆盖由宿主委派各库，不建立第二个 IOC 或表索引。
- 预检汇总失败且不调用宿主；执行首错中止，`Apply` 前入栈，含失败步逆序 `Dispose`，正常停机同序。`PackReport` 记录阶段、来源、执行步骤及清理异常；释放失败继续清理并进入 `Faulted`，须重建宿主。宿主须把业务拒绝转成异常并可撤销部分执行；对 D014 已受理不可撤销的来源，应在隔离架构中注册、按批销毁重建，不能声称从现有 `TableModel` 反注册。

### 本地文件资源挂接（主树已验）

- [LocalResourceHost](../../Assets/NexusFramework.Content/ContentPacks/LocalResourceHost.cs) 组合已有 `ILocalPackHost`，仅接管 `Mount/Resource`，其他阶段原样委派。构造时固定宿主指定的可信本地根目录及 `(来源包 ID, 逻辑键) → 相对路径` 快照。`Prepare` 不做 I/O；只有启用的资源在 `Apply` 时检查并打开。资源键在同一宿主内按 Ordinal 独占，不按包优先级覆盖；冲突报告包含键和双方来源，失败步不会撤掉其他操作拥有的挂接。
- 相对路径以 `/` 分段；拒绝空段、`.`/`..`、绝对路径、反斜线、冒号、设备名、首尾空白、尾点、平台非法文件名、目录目标和可识别的重解析点。根与文件树由宿主控制，挂接期间禁止外部替换；不是针对并发换链、硬链接或恶意文件系统的沙箱。
- `TryBorrow` 只借出共享游标的只读流，调用方不得关闭；读取器应保留底层流。每个挂接操作独占一个文件句柄，停机和回滚同走运行时逆序栈，先撤可见键再关闭。业务架构仍按 D014 整批销毁，不在 `TableModel` 中模拟反注册。
- SDK 交付边界：当前只有 `NexusFramework.ContentPacks.Sdk` 源码契约和 asmdef，兼容版本仍为 `1.0.0`。清单只声明逻辑键；路径映射、流、运行时、具体 Config 行和本地化实现均不收入 SDK。没有发行 DLL 快照、模板、打包工具、远程更新或发布动作。

原两项联验已改为借用生产宿主的流，测试架构不再代为关闭文件。新增三项覆盖同键冲突与停用后重启、来源映射快照与失败步所有权、越界和缺文件后独占重开。2026-12-13 [T025 主树联验](../tests/T025-p004-binding-cue-bridge.md) 14/14 通过（LocalPackRuntimeTests 9、LocalPackIntegrationTests 5，`Logs/T025-1213-final.xml`）。不累加以下 11 项历史结果，不代表 SDK 已发行。

### 候选 R008 验收记录（资源宿主接入前）

`Assets/Tests/ContentPacks/` 的 `LocalPackRuntimeTests.cs` 和 `LocalPackIntegrationTests.cs`（Editor 程序集 `NexusFramework.ContentPacks.Tests`）。Roslyn C# 9 使用 Unity 本地引用离线编译 SDK、编排器、Localization 和测试程序集通过；另用 .NET 10 引用包、项目缓存的 Core、Config、Luban.Runtime 和 Unity NUnit 2.0.3 包编译并反射逐个执行 `[Test]` 方法，11/11 通过；三个内容包 asmdef 可解析，共 13 个 meta GUID 互异。Unity 2022.3.62f2c1 已在 `f52c54c` 加工作区改动导入并运行，`Logs/is004-first.xml` 中 LocalPackRuntimeTests 9/9、LocalPackIntegrationTests 2/2；该批另有两例官方 GAS 数值失败。

| 用例 | 核对项 |
|---|---|
| `ManifestRejectsInvalidKeysAndSnapshotsDeclarations` | 非法键、区间与声明快照 |
| `PartialBundleOrdersServicesMountsAndReleasesInReverse` | 部分启用、覆盖与扩展、三类挂接、精确目标、逆序释放与重启 |
| `EqualPrioritiesUseReadyDependencyThenOrdinalOrder` | 同级依赖与确定性排序 |
| `PreflightAggregatesVersionDependencyCyclePriorityAndTargetFailures` | 聚合失败且宿主未调用 |
| `BundleCyclesVersionMismatchAndDuplicateSourcesRejectCatalog` | Bundle 环、版本及重复来源 |
| `TiedReservedAndUnknownServicesAbortBeforeRegistration` | 服务同级冲突与白名单 |
| `PartialMountRollsBackFailingStepAndAllowsCleanRetry` | 部分挂接撤销后可重试 |
| `StartupAndRollbackFailuresAreReportedAndPoisonReuse` | 启动与回滚失败汇总、禁止复用 |
| `StopRejectsReentryAndContinuesAfterReleaseFailure` | 重入保护与清理异常隔离 |
| `LocalFileAndMergedDataAndTextAreReleasedBeforeCoreOnlyRestart` | 真实本地文件、表与文本覆盖，停机清理后仅启动本体，无补丁残留 |
| `TableFailureAndUnresolvedTextDiscardBatchBeforeSameIdRetry` | 受理后表失败、合并后文本解析失败分别销毁隔离架构；同 ID 重建成功 |

前九项使用记录型宿主。后两项仅在测试程序集接入 `Architecture`、`TableModel`、`MemoryDataPackSource`、`LocalizationCatalog` 和 `Potion.txt` 文件流，断言停机及回滚后架构关闭、旧表不可见、文本来源移除、文件句柄关闭。未联验真实服务替换或 Addressables Catalog，未实现远程更新、运行期程序集加载和 SDK 发行打包。

### 仍未裁决或不在本地切片的范围

本地对象协议以外的历史议题仍保留：

- 两层清单 schema、契约版本与 bundle/pack 依赖格式、局部启用时的加载/校验/诊断、各阶段接口和失败隔离；签名与信任模型、可支持运行期 mod 的实际发布平台。
- 服务白名单、同级冲突诊断细则、是否支持装饰/包装，SDK 明确收入哪些 API/Trait，运行期如何保持跨版本标识与加载顺序稳定（含 [B002 的跨包读档问题](B002-config-and-item-boundaries.md#未决与触发条件)）。
- 资源与 Addressables group/label/catalog 的映射、生命周期与加载策略；本地化排序是否可由用户调节、重建成本与报告，及 [R009/R010 同来源分表覆盖](../requirements/R009-localization.md#同来源分表覆盖)；本轮没有裁决注册身份。

历史依据：[四元组开题与 C1–C10][kickoff]（记录于 `core-v2.0.0`，不与现行需求并列维护）。

[kickoff]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/brainstorms/2026-08-01-content-pack-quadruple-kickoff.md
