# T028 独立验收：Content 宿主与交付矩阵

环境：Windows 10 x64，Unity `2022.3.62f2c1`（`92e6e6be66dc`）。基线 `0db5221`；后续以该基线加当时开发树快照验证。Unity 均指实际 Editor / Player；不使用 .NET 探针替代。不修改已打开的工程或生产文件，不把本轮数据并入 T025。命令、XML 和日志保留在 `%TEMP%/nf-p005-bg0mofym/`，各批次的 `*.command.json` 保存完整参数；Assets 批次另保留 `*.sources.sha256`。

## M1：缺失格式键红绿测

旧源码从 Git `0db5221` 解出 Core 和 Localization 到隔离 Assets 工程，再加入同一份 `LocalizationCatalogTests`。绿测是另一份独立工程，只替换 `LocalizationCatalog.cs`。运行 `Unity.exe -batchmode -nographics -projectPath <snapshot> -runTests -testPlatform EditMode -testFilter LocalizationCatalogTests -testResults <xml> -logFile <log>`。

| 用例 | 旧实现 | 修复后 |
|---|---|---|
| `FormatReturnsMissingKeyVerbatimAndTracksItOnce`：`core:ui.missing`、`core:ui.{0}`、`core:ui.{name}` | 普通键通过；`{0}` 被替为 `core:ui.Player`；`{name}` 抛 `FormatException` | 三例通过；返回原键，Format 单独记录缺失，Get 与 Format 同语言去重，无记录查询保持空队列 |
| `FormatUsesCurrentCultureForFallbackTemplate` | 通过 | 通过；`zh-CN` 回退命中英语模板，使用调用方 `fr-FR` 区域性输出 `12,5` |
| `FormatDoesNotHideInvalidTranslationTemplate` | 通过 | 通过；实际命中坏模板仍抛 `FormatException`，不记缺失 |
| 同夹具总计 | **9 通过、2 个预期负例** | **11/11 通过** |

证据：`m1-red.xml`、`m1-green.xml` 与同名日志。Unity 日志分别完成运行并声明退出码 2/0；本机两个自有批处理进程都在退出阶段滞留至外层 420 秒超时，实际进程退出码不计为 2/0。XML 早于退出阶段写完。

## M2：参考宿主与真实契约

由测试直接驱动 `LocalContentDemoHost`、`LocalContentDemoSample` 和生产绑定，不重写一套假宿主。测试复制样例文件到每例自己的临时目录；Core、Config、Localization、WideTableAdapter 和文件资源均走真实入口。`assets-m2-v2.xml` 中真实宿主夹具 **19/19**，通用 Runtime **11/11**（本轮新增两例），已有编排/资源联验 **5/5**。

| 测试方法 | 断言 |
|---|---|
| `LocalPackRuntimeTests.ActiveIdsRemainPrivateDuringApplyAndRelease` | 正常与最后一个 Start 抛错：启动过程中和首次释放前均未暴露活动来源，失败的 Apply 也参与逆序释放 |
| `LocalContentDemoHostTests.SamplePublishesCompleteBatchThenDisposesBeforeCoreOnlyRestart` | 一次性启用序列、Core 补丁赢家与扩展次序、每包一次数据挂接、三包最终数据/文本、TextHit 来源与分表 ID、语言空单元格回退、资源先于 Core Init 挂接且晚于 Deinit 关闭、旧订阅不响应、同核心 ID 新实例 |
| `InvalidActiveBindingsRejectPreflightWithoutAccessingData`、`EmptyAndCoreOnlySelectionIgnoreDisabledDependenciesAndBindings` | 四类坏绑定未调用服务工厂、数据源或 Core Init，且没有遗留文件句柄；禁用来源的缺失绑定不干扰；空选择不建架构 |
| `ResourceFailureReleasesFirstFileWithoutStartingCore` | 第二文件缺失或逻辑资源冲突，定位来源与 Part；第一资源重新可独占打开，无架构副作用 |
| `SecondDataPartFailureClearsFirstPartAndCanRetrySameIds` | 逐源分别断言物品与标签加载、共同断言读取顺序和原包 ID；第一表已解码，第二表失败定位 `core / demo.labels / tbcontentlabel`；私有失败批次不发布，原 ID 可重试 |
| `TextPartReportsProvenanceAndRejectsOnlyStructuralFailures` | 同来源兄弟表冲突与目标外行均阻断，孤儿/待校验只报告；修正后查询值、来源、表身份正确 |
| `ResolveMissingLabelOrTextBlocksAllStartSteps` | 终态跨表外键不存在或译文缺失时阻断订阅与 Start，正常释放后可重试 |
| `CoreInitializationFailureDisposesAlreadyStartedUtilityAndAllowsRetry` | 业务组件初始化失败后，真实已 Init 的胜出 Utility 已 Deinit，资源释放，原 ID 可重试 |
| `PartialStartReportsRootAndCleanupFailuresAndContinuesReleasing`、`StopWithCoreDisposeFailureRevokesPublicationAndFaultsHost` | 订阅/后续 Start 失败也会撤销；同时保留主错误及逆序清理错误；清理继续关闭文件，故障宿主不复用 |

## M3：安装、Player 与标识矩阵

| 矩阵单元 | 结果 | 证据 |
|---|---|---|
| 主工程 Assets / EditMode（隔离的完整快照） | 单轮 **202/202**，实际退出 0：ContentPacks 35、Localization 11、LocalizationForConfig 4、Config Data Packs 48、标识矩阵 36、受影响 Core 68（Composition 44、FactoryId 8、CarrierNamespace 3、DeferredShutdown 10、CarrierTagServiceLifecycle 2、MultiArchitectureIsolation 1） | `assets-reviewed.*`（评审加固后）；初次合并 `assets-final.*` 同为 202/202。增量 `assets-m2-v2.*` 的 134 与 `core-regression.*` 的 68 属同一集合，不重复计数。初轮 `assets-m2.*` 因测试调用 Unity NUnit 不支持的 `Assert.Multiple` 未编译，不算生产回归 |
| 干净 UPM：Core + Content，不装 Config | **23/23 通过**，实际退出 0。已编译及已加载均无 Config、可选适配及其测试；Localization 11、Runtime 11、装载边界 1 | `upm-without-config.{log,xml,command.json}` |
| 干净 UPM：Core + Content + Config | **27/27 通过**；自然检测 `NF_CONFIG_AVAILABLE`，适配程序集实际存在，真实 `WideTableAdapterTests` 4/4；Unity 报告退出 0，外层等退出滞留至超时 | `upm-with-config.{log,xml,command.json}` |
| 独立 UPM 项目的 Player | **Windows x64 Mono 构建及运行通过**：Editor 和 Player 实际均退出 0，Player 输出 `P005_PLAYER_SMOKE_PASS`。验证真实资源/多表/服务、第二译表身份、法语回退、停止撤销、core-only 重启 | `player-build.*`、`player-run.*`、`player-sources.sha256`（9/9 样例 C# 与数据文件同 Assets 快照）、临时 `P005Build.cs`、`P005PlayerSmoke.cs` |

UPM 工程初始只有 `Assets` 测试和干净项目设置，不继承主工程 Library、Assets 源码、编译符号或 Config 存在状态。用 `file:` 安装同一份打包目录快照：Core 2.2.0、Content/Config 0.1.0-pre.1；Config 组合显式安装现有 Luban 缓存的 1.2.0 作为本地依赖。测试框架按注册包 1.4.6 解析。无 Config 工程的测试 asmdef 不引入适配器引用。这不是远端 tag、发布后的包拉取或其他平台/后端验收。

`ContentIdentifierMatrixTests` 比较三个模块的公开 API：包 ID 基本矩阵、64/65 长度、SDK Part 键对 `core` 的独立限制；Config 通过真实逐表合并、Localization 通过真实目录注册对照带花括号、连续点、空白、控制符、BMP 与补充平面大写的行键。全部 **36/36**；该矩阵未发现三者接受规则漂移。

## 性能口径

- `ContentStartupPerformanceTests.RecordLocalPackStartupAndCatalogCosts`：固定十万总行贡献和 8 语言，1 / 10 / 50 来源，互斥键、完全重叠和非英语 10% 稀疏列；每种输入 3 样本。样本 0 是该组合新目录首轮，1/2 是同输入新目录重复运行，不等同于重新启动编辑器或清 OS 缓存。真实 Runtime 只把 Text Part 交给真实目录，排除输入构造、文件 I/O 及样例 Config/Core 成本。目录耗时为 `ReplaceTable` 累加。堆高水位仅在每次替换结束采样，是下界而非瞬时真实峰值；常驻为完整 GC 后较基线的托管差值。另测最后一表重载、禁用/恢复目标、百万次直接查询，同时核对覆盖优先级、来源及稀疏回退。
- `RecordLocalPackManagedAllocations`：单独启用 Unity Profiler 采 `GC Allocated In Frame` 的同步 `CurrentValue` 差值，不把采集开销纳入计时轮。每种输入一次，分别记录**输入构造累计分配**、整批累计分配、最重单次表挂接累计分配、末表重载累计分配；累计分配可以多次回收重用，不等同于同时占用。`mono-alloc-probe.log` 单独验证已知 1 MB / 2 MB 数组分别计为 1,000,032 / 2,000,032 B。首轮 `GC.GetAllocatedBytesForCurrentThread()` 在 Unity Mono 始终返回 0，弃用这一列，不解读为零分配。
- 单表对照：`assets-m2-v2.xml` 的 `LocalizationCatalogTests.MeasureEightLanguagesBuildRebuildAndDirectHits`，10 万键 × 8 语言，构建 **141.46 ms**、替换 **139.43 ms**、托管增量 **10,027,008 B**、直接命中 **87.28 ns/op**。这是本轮数据，不并入 T025。

计时 27 样本、分配 9 样本，两个显式测试均 **1/1 通过**，Unity 进程实际均退出 0。证据为 `multi-source-perf-reviewed.{log,xml,command.json}` 和 `multi-source-alloc-reviewed.{log,xml,command.json}`。评审后加强了逐源路由、预检工厂哨兵和真正改变可见文本的重载断言。计时轮不采样堆；表中除冷/热范围外均为三样本中位数。禁用/恢复测的是目标包 `core`，不是卸载贡献源。查询列分别表示完整键集（稀疏组约九成走英语回退）和首个活跃 `zh` 视图已知命中的键集；不同形状的工作集不等同。

| 输入形状 | 来源 / 唯一键 | 首轮 / 热启动 ms | 目录累计 ms | 末表重载 ms | 禁用 / 恢复 ms | 完整集 / 直接命中 ns/op |
|---|---:|---:|---:|---:|---:|---:|
| 互斥键 | 1 / 100,000 | 155.01 / 128.70–129.88 | 129.77 | 129.83 | 0.02 / 0.02 | 87.37 / 87.37 |
| 互斥键 | 10 / 100,000 | 1045.04 / 1008.36–1027.95 | 1027.78 | 163.81 | 0.04 / 204.36 | 117.61 / 117.61 |
| 互斥键 | 50 / 100,000 | 4737.51 / 4710.21–4789.71 | 4736.70 | 155.66 | 0.12 / 564.70 | 117.91 / 117.91 |
| 完全重叠 | 1 / 100,000 | 131.39 / 131.64–132.37 | 131.56 | 129.74 | 0.01 / 0.02 | 89.83 / 89.83 |
| 完全重叠 | 10 / 10,000 | 666.98 / 670.19–671.52 | 670.03 | 111.14 | 0.04 / 98.63 | 99.36 / 99.36 |
| 完全重叠 | 50 / 2,000 | 2670.23 / 2655.04–2656.93 | 2656.39 | 101.76 | 0.13 / 98.15 | 98.79 / 98.79 |
| 稀疏语言 | 1 / 100,000 | 60.09 / 59.76–60.50 | 60.01 | 60.09 | 0.01 / 0.02 | 150.60 / 91.40 |
| 稀疏语言 | 10 / 100,000 | 242.00 / 233.47–234.12 | 233.96 | 39.36 | 0.05 / 32.27 | 188.40 / 115.33 |
| 稀疏语言 | 50 / 100,000 | 962.06 / 976.77–1052.44 | 976.24 | 73.06 | 0.15 / 35.92 | 197.96 / 131.99 |

| 输入形状 | 来源 | 输入构造分配 MiB | 启动累计分配 MiB | 最重单次挂接 MiB | 末表重载分配 MiB | 堆高水位采样下界 MiB | 常驻托管增量 MiB |
|---|---:|---:|---:|---:|---:|---:|---:|
| 互斥键 | 1 | 152.51 | 9.66 | 9.64 | 9.64 | 9.66 | 9.65 |
| 互斥键 | 10 | 150.91 | 383.88 | 98.00 | 98.00 | 197.46 | 61.95 |
| 互斥键 | 50 | 155.60 | 1959.14 | 99.18 | 99.17 | 500.59 | 59.07 |
| 完全重叠 | 1 | 152.51 | 9.65 | 9.64 | 9.64 | 9.66 | 9.05 |
| 完全重叠 | 10 | 141.32 | 35.30 | 3.81 | 3.81 | 35.38 | 13.13 |
| 完全重叠 | 50 | 144.65 | 42.42 | 0.88 | 0.87 | 43.69 | 10.10 |
| 稀疏语言 | 1 | 39.50 | 7.66 | 7.66 | 7.66 | 7.72 | 7.72 |
| 稀疏语言 | 10 | 39.50 | 85.75 | 17.32 | 17.32 | 86.82 | 16.77 |
| 稀疏语言 | 50 | 40.48 | 407.96 | 17.17 | 17.16 | 160.44 | 17.48 |

**判读：** 互斥键 50 来源启动约 4.7–4.8 s，耗时几乎全部在逐表目录替换；分配约 1.91 GiB 是累计量，不能当作峰值或常驻。输入形状显著改变成本；真实项目的冷启动与内存预算、Player 性能未测，不能据此把单表预算套用多包，或直接认定 M4 达到扩展门槛。

## 未覆盖边界

- 未跑全仓所有测试；只覆盖上述 Content、Core、Config 受影响集合。未做 IL2CPP、非 Windows、远端 Git URL / 已发行标签验证；Player 仅联装 Config 组合和一次 Mono 冒烟。
- 没有测原生或进程级峰值、业务资源大文件吞吐、真实项目全链路启动预算、异步 / 跨线程变化或热切换。运行时借用流不是对不可信输入的安全隔离测试。
- 未改生产源码、Demo 或实现文档；未创建提交、切分支或发布包。

## M4 前置证据：Windows x64 Mono Player 性能基线（2026-12-14）

这是补测，不是 M4 实现或立项验收。使用 Unity `2022.3.62f2c1`、Windows 10 22H2、x64 Mono，隔离工程复用 M3 的本地 UPM Core + Content + Config + Luban、原样例 C# 与散文件，不复制用户工程 Library 或改正式项目设置。原始证据在 `%TEMP%/nf-p005-bg0mofym/m4-player-evidence/`，逐样本保留 `.log`、`.stdout.txt`、`.json`（完整命令、实际退出码、外层进程时间、原始测量），另有 `build-*.command.json`、`build-*.log`、`build-*.result.json` 和 `sources.sha256`。临时探针与驱动保留在同一父目录；原 M1–M3 结果不变。

### 真实本地文件 Demo

`BuildOptions.None` 的发布构建实际退出 0。使用 5 个依次启动的独立 Player 进程，均实际退出 0；不清空系统文件缓存，不能把独立进程等同于冷盘。每次初始启动从 `StreamingAssets/LocalContentData` 读取真实文件，走生产 `LocalContentDemoHost.Start`；断言四张译表、两份 Config 表、补丁 Limit 20、Core 服务赢家及有序扩展、法语回退、Stop 撤销和仅 `core` 重启 Limit 10。计时只针对第一次启动；独占的外层进程时间包括引擎、断言、重启与退出。引擎 `Time.realtimeSinceStartupAsDouble` 单列为 runner 入口的引擎计时，不是 Windows 进程启动计时。

| 指标 | 五次中位数 | 范围或口径 |
|---|---:|---|
| 进程启动到退出 | 595.66 ms | 包含其他阶段，不作业务启动指标 |
| Player 入口引擎计时 | 45.32 ms | `AfterSceneLoad` 进入 runner |
| 构造清单、绑定、宿主 | 39.68 ms | `Host.Start` 之前 |
| `Host.Start` | **131.31 ms** | **129.31–132.93 ms**，含首次包调度、Core、Config 文件和本地化 |
| 本地端到端首次启动 | **172.24 ms** | 从清单/绑定构造起到 `Host.Start` 返回 |
| 译表挂接窗口 | 22.09 ms | 从最后 `data:demo.patch` Trace 到最后一个 `text:` Trace；含适配与调度，不是目录 `ReplaceTable` 累计，后者在真实 Demo 中未单独量到 |
| GC 后托管增量 | 0.20 MiB | 相对于构造清单前；包括持有的样例会话和可达输入 |
| GC 后工作集 / 私有提交 | 70.48 / 127.30 MiB | 进程绝对值，不是 Content 自身内存 |
| Windows 进程工作集高水位（起始 / Start 后读取） | 65.39 / 70.49 MiB | 自进程启动起包含引擎；不是托管瞬时峰值 |

绝对工作集、私有提交与累计分配互不等价；本轮只有样例文件，没有用户生产项目数据或获得认可的启动、内存预算。

### 合成目录负载：发布 Player 计时和常驻

1 / 10 / 50 是译文贡献来源数，另有一个只作目标的 `core`；每个组合 3 个独立进程，按轮交错、串行运行，共 **27/27** 通过且实际退出 0。构造与 `ContentStartupPerformanceTests` 的 Editor 探针一致：十万行**总贡献**、八语言、互斥键 / 完全重叠 / 稀疏列（英语完整，其余 10%）；完全重叠的唯一键分别为 10 万 / 1 万 / 2 千。输入在内存生成，不测文件、业务 Core 或 Config；`LocalPackRuntime` 正常挂接真实 `LocalizationCatalog`，不批量合并、不使用替代实现。

表中除启动范围外均为三样本中位数。启动计时从 `LocalPackRuntime.Start` 开始到返回，不含生成、预先 GC、查询断言或 Stop；目录列只累加实际 `ReplaceTable` 调用周围计时。输入已在内存基线和 GC 后读数时保活，因此托管增量不把输入统计为目录常驻。进程高水位来自 Windows `GetProcessMemoryInfo` 的 `PeakWorkingSetSize`，到 `Start` 返回采样时为止包含引擎和输入；这里不是运行至退出的最终峰值，也不是目录自身瞬时峰值。起始与终点原始工作集、私有提交及高水位均在逐样本 JSON 中。

| 形状 | 来源 | 生成 ms | 启动中位 / 范围 ms | 目录累计 ms | GC 后托管增量 MiB | GC 后工作集 / 私有提交 MiB | 进程工作集高水位（起始 → Start 后）MiB |
|---|---:|---:|---:|---:|---:|---:|---:|
| 互斥键 | 1 | 577.04 | 180.36 / 167.38–227.12 | 154.41 | 9.68 | 187.52 / 246.53 | 176.82 → 187.52 |
| 互斥键 | 10 | 547.03 | 1257.38 / 1230.70–1391.30 | 1234.91 | 61.99 | 314.11 / 379.73 | 175.68 → 314.11 |
| 互斥键 | 50 | 543.56 | 4901.16 / 4841.40–4994.60 | 4877.54 | 61.30 | 457.43 / 524.55 | 179.70 → 457.43 |
| 完全重叠 | 1 | 566.91 | 168.59 / 166.37–168.77 | 146.26 | 9.68 | 187.37 / 246.18 | 176.75 → 187.38 |
| 完全重叠 | 10 | 514.04 | 724.62 / 724.02–731.76 | 701.93 | 13.19 | 198.59 / 258.11 | 167.45 → 198.59 |
| 完全重叠 | 50 | 507.15 | 2684.75 / 2677.59–2807.36 | 2661.73 | 10.54 | 192.21 / 263.63 | 171.95 → 192.22 |
| 稀疏语言 | 1 | 169.94 | 99.05 / 98.75–100.35 | 78.03 | 7.74 | 104.23 / 168.65 | 95.54 → 104.23 |
| 稀疏语言 | 10 | 172.11 | 359.54 / 357.50–362.53 | 336.59 | 16.83 | 141.22 / 202.79 | 96.42 → 141.22 |
| 稀疏语言 | 50 | 167.67 | 1191.74 / 1161.71–1205.43 | 1166.88 | 17.98 | 169.61 / 234.25 | 97.69 → 169.61 |

### 独立分配轮：Development Player

发布 Player 的额外 Demo 校准进程业务断言通过、退出 0，但计数器未校准（`calibrationBytes=-1`），**不报道发布构建分配量**。同源码另构建 `BuildOptions.Development`（实际退出 0），每个进程均用已知 1 MB 数组实测 `GC Allocated In Frame.CurrentValue` 增加 **1,000,032 B**；再用同线程同步差值计量。1 个真实 Demo 加 9 个合成组合，各一次独立进程，**10/10** 通过且退出 0；分配轮开启 Profiler 和表间托管堆采样，不混入发布计时。真实 Demo 清单、绑定和宿主构造累计 **0.06 MiB**、`Host.Start` **225,299 B（0.21 MiB）**，无目录分项，未采托管峰值。

| 形状 | 来源 | 输入生成累计 MiB | 整批启动累计 MiB | 目录调用累计 MiB | 最重单表累计 MiB | 表间托管堆高水位增量下界 MiB |
|---|---:|---:|---:|---:|---:|---:|
| 互斥键 | 1 | 152.51 | 9.66 | 9.65 | 9.65 | 9.70 |
| 互斥键 | 10 | 150.92 | 383.89 | 383.87 | 98.00 | 128.30 |
| 互斥键 | 50 | 155.61 | 1959.15 | 1959.08 | 99.18 | 177.82 |
| 完全重叠 | 1 | 152.51 | 9.66 | 9.65 | 9.65 | 9.69 |
| 完全重叠 | 10 | 141.33 | 35.31 | 35.28 | 3.81 | 29.95 |
| 完全重叠 | 50 | 144.65 | 42.43 | 42.36 | 0.88 | 19.45 |
| 稀疏语言 | 1 | 39.30 | 7.67 | 7.66 | 7.66 | 7.75 |
| 稀疏语言 | 10 | 39.30 | 85.76 | 85.74 | 17.32 | 40.02 |
| 稀疏语言 | 50 | 40.28 | 407.97 | 407.90 | 17.17 | 52.21 |

### 命令、探针和判读

计时均为实际 Player 可执行文件，`-batchmode -nographics`，不是 Editor 测试。CPU 为 Intel Family 6 Model 60、Player 报告 4 个逻辑处理器；`platform.json` 和各样本记录完整环境。构建启动参数为 `Unity.exe -batchmode -nographics -projectPath <隔离工程> -buildTarget Win64 -executeMethod P005PerfBuild.Release -quit -logFile <日志>`；Development 把入口改为 `P005PerfBuild.Development`。实际参数（含路径）以 `build-*.command.json` 和逐样本 JSON 的 `command` 为准。临时同名 exe 按各构建目录区分，例如从发布构建目录运行：

```bash
./P005PlayerPerf.exe -batchmode -nographics -logFile first-demo.log -p005Workload demo -p005Shape real -p005Sources 3
```

```bash
./P005PlayerPerf.exe -batchmode -nographics -logFile synthetic-50.log -p005Workload synthetic -p005Shape disjoint -p005Sources 50
```

分配样本使用 Development 目录的同一命令并附加 `-p005Alloc`。`run_player_perf.py` 的 `prepare` 固定隔离输入和源码 SHA；`build`、`sample` 保存实际参数、退出码和日志，`main` 分开执行 Demo、矩阵、分配轮；`summarize_player_perf.py` 的 `summarize` 按构建和负载汇总原始 JSON。临时 C# 方法职责：

| 类型 / 方法 | 验证或采样职责 |
|---|---|
| `P005PerfBuild.Release`、`Development`、`Build` | 固定 Windows x64 Mono、独立空场景、区分两类产物与构建标记 |
| `P005PlayerPerf.Run`、`Option`、`Calibrate`、`Measure`、`Result` | 从真实 Player 生命周期进 runner，选择单次样本、校准计数器并发原始 JSON；断言失败退出 1 |
| `P005PlayerPerf.MeasureDemo` | 原样例文件和生产宿主，核对真实资源、Config 两表、Core 服务、译表来源与生命周期、仅 `core` 重启 |
| `P005PlayerPerf.MeasureSynthetic`、`Input` 构造器 | 固定规模，逐一验证全部唯一键的命中，并检查最高来源、表 ID、直接命中/回退、缺失键和 Stop |
| `CatalogHost` 构造器和 `Prepare`；`CatalogHost.Operation` 构造器、`Apply`、`Dispose` | 真实调度逐来源挂接、隔离 `ReplaceTable` 时长、可选的分配和堆采样。`Dispose` 不卸表：合成目录由单次进程持有，不测逐表撤销 |
| `P005PlayerPerf.Baseline`、`MemoryAfterStart`、`Milliseconds`、`Check`；`ProcessMemory.TryRead` | 统一计时时钟，记录阶段外 GC 和 Windows 原生进程内存，检查成功状态 |

**判读：** 50 个互斥来源中位 **4.90 s**，其中 **4.88 s** 累计在逐表替换（约 99.5%），而完全重叠、稀疏分别约 **2.68 s、1.19 s**。Development 同互斥组目录累计分配约 **1.91 GiB**，不能当作峰值、常驻或发布构建数据。表间托管采样及 Windows 整进程高水位都不能回答目录内部真实瞬时峰值。结果确认了这一**合成**负载下的热点，不能推断真实业务项目超预算；没有改变生产实现、正式场景、版本或用户工程设置，也没有启动 M4。

## R1–R4：参考宿主审查修复回归

新增场景集中在 `Assets/Tests/ContentPacks/LocalContentDemoHostTests.cs`。红测以 `%TEMP%/nf-p005-bg0mofym/assets-m2-v2` 中已验的修复前生产文件为基线，只覆盖新测试文件；Unity `2022.3.62f2c1` 的 Assets/EditMode，实际退出码 **2**，**1 通过、6 个预期失败**。源码指纹、完整命令、结果 XML 和日志见同目录父级 `r1-r4-contract-red.*`；第一轮宽松断言的 `r1-r4-red.*` 结果相同。没有还原共享树。

| 项 | 场景与断言 | 历史快照 |
|---|---|---|
| R1 | `ArchitectureShutdownBeforePublishRejectsBatch`：真实 `IBelongToArchitecture` Utility 在 `FormatLabel` 内关停自身架构后正常返回，或在仅启用 `core` 的最后一个 Start 回调关停；报告失败、不可公布 `Current`/活动 ID、文件可独占打开。前者不进入 `start:core`。 | 两例都误报启动成功 |
| R2 | `PublishedTextViewDoesNotExposeCatalogOrRegistry`：公开 Reader 既不能转 `LocalizationCatalog`，也不能转注册器；读查询、命中来源和规范化后的单次语言事件仍可用。既有样例测试改用保留的旧读视图、宿主语言 API 和新批次对照，不强转目录。 | 公开 `Text` 的运行时对象是 `LocalizationCatalog` |
| R3 | `LanguageNotificationRejectsReentrantMutationBeforeNextListener`：A 试图嵌套切换语言和 Stop；B 只收到原始 `en → fr` 一次，观察到 `fr`、`Running` 和原有效会话。`ThrowingLanguageListenerDoesNotLeaveHostProtected` 验证异常监听者后正常切换与 Stop。 | B 收到两次，先看到嵌套的 `fr → ja`；异常后的切换/停机原先就能通过，是保护新增后的对照 |
| R4 | `SharedUtilityCannotBeClaimedBySecondHost`：两个独立宿主的工厂返回同一普通 Utility；在首批已启动及仍处于 `Init` 时分别尝试，第二批必须拒绝、首批保持查询及 Utility 可用，首批停止只清理一次；正常清理后第二宿主可重新取得同一实例。 | 两例中第二宿主都误报成功 |

稳定修复快照的首批宿主 `r1-r4-green-host.xml` **26/26**（7 新例及原 19 例）。XML 已完整写入，Unity 测试运行器报告退出 0；外层等待进程退出超时，只终止本次隔离的 Editor，未将其记为实际退出 0。`r1-r4-green.sources.sha256` 记录生产宿主及测试文件；绿色 R4 在红测注入和拒绝断言之外，额外验证正常释放后可以再取得实例。

同一稳定 Assets 快照的合并专项 `r1-r4-green-all.xml` **209/209**，无失败、跳过或不确定。逐个完整名比对 `assets-reviewed.xml`，原 202 项全在，仅新增上述 7 例，见 `r1-r4-green-case-parity.txt`；26 项宿主批不重复计数。两批 Unity 测试均报告退出 0，但外层分别在 205 / 125 秒等待到期后终止各自独立 Editor，不把包装脚本退出 0 当成 Unity 正常退出。完整命令见 `r1-r4-green-{host,all}.command.json`，该轮未重跑性能或扩大安装矩阵，未改生产源码或用户工程设置。
