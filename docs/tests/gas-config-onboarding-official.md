# IS002 GAS 官方表格首切验收

## P004 独立宿主复验（2026-12-12）

使用 `f52c54c` 加工作区未提交文件的副本，Windows Unity `2022.3.62f2c1`。按 [D017 独立宿主方法](../designs/D017-architecture-deferred-shutdown.md#独立宿主与外部协调接口) 为各组合新建空项目，不复制主工程 Library 或锁文件。显式声明本地 `file:../Local/…` 包，Test Framework 请求 `1.1.33`；含 ECS 的宿主解析到 `1.4.6`、Entities `1.3.15`。各次 EditMode 分别核对 NUnit XML、进程退出码和总耗时（上限 360 秒）。

| 宿主与测试输入 | 实测结果 | 退出码 / 总耗时 |
|---|---|---|
| 本地 Core `2.1.3-pre.1` + ECS `0.1.0-pre.1` + GAS `2.1.2`；Assets 下放 `NexusFramework.Config`、`NexusFramework.GAS.Config` 源码及 `Tests/GasConfigOfficial`，按全名过滤 `EditorToolsValidateAndGenerateEmptyProject` | `Gas-explicit.xml` 1/1 通过；从已安装包定位 11 表、22 工作簿模板，带空格路径执行源校验、生成和 `--check`，22 份 JSON 均为 `[]` | 0 / 162.92 秒 |
| 上述 GAS 宿主再次启动，不加过滤器 | `Gas-suite.xml` 9 通过、0 失败，仅跳过已单跑的显式用例；含创建 26 件、补 1 保留 25、重跑保留 26，及本体/覆盖属性、时间轴效果与 Cue、废除和缺失引用诊断 | 0 / 24.86 秒 |
| Core + Config 源码，不装 ECS、GAS；`Tests/ConfigDataPacks` 和两份 `tbconfigdemoprobe.json` 按 D017 布置 | `Config.xml` 48/48 通过 | 0 / 40.20 秒 |
| 本地 Core + ECS，原样复制 `Tests/ECSCarrier` | `Ecs.xml` 56/56 通过；`Ecs.log` 报告 `Test run completed. Exiting with code 0`，最后记录许可通道断开，但进程未正常退出 | 超时（360 秒阈值，含回收 404.83 秒） |
| 另一空项目，同一 Core + ECS 输入，额外加 `-nographics` | `Ecs-null.xml` 56/56 通过，用例全名集合与 `Ecs.xml` 相同，不重复计数 | 0 / 270.73 秒 |
| 仅本地 Core，按 D017 排除三份依赖内部接口或夹具的文件，程序集改名 `Clean.Consumer` | `Public.xml` 235/235 通过，进程未正常退出 | 超时（360 秒阈值，含回收 395.79 秒） |
| 原 `Public` 宿主加 `-nographics` | `Public-reuse-null.xml` 235/235 通过，NUnit 用时 0.73 秒 | 超时，无正常退出码 / 360.12 秒 |
| 原 `Ecs` 宿主加 `-nographics` | `Ecs-reuse-null.xml` 56/56 通过，NUnit 用时 1.39 秒 | 超时，无正常退出码 / 360.59 秒 |

原始 XML、同名 `.log` 和记录进程结果的 `.json` 位于本机 `%TEMP%\NF017-nflc13dp`。保留两份原宿主的 Library，串行复跑；用例全名和结果分别与默认模式逐项一致，默认模式证据未覆盖。两种模式下原宿主均在写出 XML 后超时，不能按进程成功签收。另一空项目 `Ecs-null` 曾正常退出，但 `-nographics` 未能消除原宿主的退出超时，根因未定。

**退出阶段定位。** `Public-reuse-null.log` 和 `Ecs-reuse-null.log` 的命令行同时包含 `-disableManagedDebugger` 和 `-nographics`。两组均在写出 XML、输入系统关闭、许可通知及主通道成功断开后停止记录。正常结束的 `Ecs-null.log` 和 `Config.log` 在同一位置后继续输出 `Cleanup mono` 与 `PlayerConnection::Cleanup`。这是最后可见日志的分界，不能据此判断是许可服务、Mono 还是项目代码阻塞。对照复跑保留原宿主、Library、无图形模式及 360 秒上限，省略 `-disableManagedDebugger`，按完整用例名和结果对比，并单独采集进程返回值。

省略 `-disableManagedDebugger` 的批处理对照：`Public-debug-default.xml` 235/235，与上一轮逐项一致，进程 360.33 秒超时。`Ecs-debug-default.xml` 56/56，与上一轮逐项一致，进程 363.50 秒超时（含回收）。省略该参数未解决退出问题。外层脚本返回 0 仅表示采集结束，两个 Unity 进程均未自然退出。

**图形编辑器启动对照。** 直接打开原 `Public` 和 `Ecs`，两个窗口均进入主界面且响应，启动日志未见 `error CS`。`Public-gui.log:167–172` 中 Bee 将 `Library/Bee/TundraBuildState.state` 重命名为 `.state.map` 失败（退出码 2），出现安全模式提示；第 174 行确认退出安全模式后重新编译，第 178 行 Bee 返回 0，日志报告 `Tundra build success`，`NexusFramework.dll` 和 `Clean.Consumer.dll` 均已生成。`Ecs-gui.log` 同样报告构建成功，Core、ECS 和 ECS.Tests 程序集均存在。两个编辑器主窗口均响应。此为已有 Library 的增量构建，不能据此归因批处理退出超时。主项目无图形批处理对照 `Logs/p004-main-batch-control.xml` 369/369，同名 `.json` 确认进程退出码 0；与独立宿主不是同一用例集。

**Public 空缓存对照。** `PublicFresh-j825dkkt` 只复制原项目的 `Assets`、`Packages`、`ProjectSettings`、`Local`，未复制 `Library`。`-batchmode -nographics` 下 `PublicFresh-j825dkkt.log:299` 报告构建成功（15.43 秒），未复现 Bee 重命名错误。XML 235/235，完整用例名及结论与 `Public-debug-default.xml` 一致。`PublicFresh-j825dkkt.json` 记录 `matched=true`、`code=timeout`，等待 360.02 秒未取得 Unity 自然退出码；返回 1 的是外层校验脚本。空缓存下仍复现退出超时，说明该现象不依赖旧 Library 或本次 Bee 重命名报错。

**退出后线程采样。** 对仍存活的 `PublicFresh-j825dkkt`（PID 52300）查询 Windows 等待链：33 个线程均只返回自身节点，未检测到循环等待。另取 4.028 秒 CPU 增量，线程 28584 用户态 4000 ms、内核态 0 ms；旧 PublicRetry（PID 23916）线程 52964 和 ECSRetry（PID 67332）线程 64708 同期用户态分别为 3968.75 和 3953.125 ms。三组均有线程持续占用接近一个逻辑核心，不是所有线程都在休眠。等待链不能排除自旋或其他同步问题；未获取热点线程调用栈，尚不能归因到具体模块。

**原生调用栈复现。** `PublicSample-g2caqo3r`（PID 65944，`-batchmode -nographics`）235/235 后仍占用 CPU。约 2 秒内线程 38092、41188 分别消耗 2093.75、2046.875 ms CPU。DbgHelp 对两线程各采样 16 次（本地 `Logs/p004-public-65944-stacks.json`）：38092 全部命中 `Application::CoreShutdown → JobSystem::ShutdownJobThreads → ujob_shutdown → ujob_wait_all`；41188 全部命中 `ujob_execute_job → CurlExecutor::CurlExecute`，其中 9 次见 `curl_multi_perform`。已定位退出等待阶段及并发活跃作业，尚不能确定请求发起方、具体请求或该作业是否唯一阻塞源；不能外推到 ECS。此轮不计自然退出成功。

**无 NF 最小对照（2026-12-13）。** `NoNexus-sr6zzvp4` 使用相同 Unity 2022.3.62f2c1 与 `-batchmode -nographics -runTests -testPlatform EditMode`，新建空项目，仅声明 Test Framework 1.1.33。锁文件只有测试框架、NUnit、IMGUI、JSONSerialize，不含 NF。`ExitControl.MinimalEditMode` 仅调用 `Assert.Pass()`，XML 1/1 通过（0.060 秒）。日志止于许可通道断开，未见 `Cleanup mono`。同名 JSON 记录 PID 58188、`code=timeout`、总耗时 360.19 秒（含回收）；外层脚本退出 0 不代表 Unity 自然退出。临时进程已回收。无 NF 也能复现此现象，但本轮未采集原生栈，尚不能确认与 Public 的 Curl 作业同因。

**退出对照复核。** 三个滞留批处理已手动停止，不计自然退出。对照保留的 `Ecs` 与 `Ecs-null` 目录，`Local` 610 个文件、包清单和锁文件逐字节一致，`Assets` 仅两个目录 meta 不同。项目设置仅发现产品标识、名称相关字段及 `PackageManagerSettings.asset` 是否存在的差异（原项目后来曾用图形编辑器打开）。`Ecs`、`Ecs-reuse-null`、`Ecs-debug-default` 与 `Ecs-null` 四份 XML 的 56 项全名及结果一致，只有最后一组出现 `Cleanup mono` 并正常退出。不能用源码或包版本差异解释这组结果。

### Persistent 分配归属（2026-12-13 离线复核）

`Ecs-null.log:12530–12531`、`Gas-suite.log:2034–2035` 在 `Cleanup mono` 后各报告 `Leak Detected : Persistent allocates 1 individual allocations`，均无分配栈。同一 Gas 项目仅跑空表生成的 `Gas-explicit.log:9853` 也到了 `Cleanup mono`，未见该警告。两次各一笔不表示同一分配点，更不能按用例数推算泄漏量。没到此阶段的日志不能作阴性对照。此项独立于退出超时。

**所有权核对。** `ECSRuntimeService.cs:77,138–148` 创建独立 World，反初始化先执行 `ShutdownExtension()`，在 `finally` 释放仍存活的 World。战斗扩展另在 `BattleRuntime.cs:93–102,199–218` 创建 `SingletonGameplayTagMap.Map`（Persistent），关闭时遍历 ASC 根并在 `finally` 释放 Map、销毁单例。`SDestroyEffects.ReclaimCarrier` 处理关联效果和技能；`CleanupAbilityHelper.DisposeAllAbilityNativeArrays` 回收技能标签及消耗、冷却原型，`SDestroyEffects.DisposeAllNativeArrays` 处理效果标签、周期和溢出原型、Cue 列表。存在释放入口不证明每个分配都到达入口，也不能用 World 销毁替代容器释放。两份宿主 ECS 快照与复核时主树的同路径 C# 文件忽略行尾后仅 `CueHelper.cs` 不同，不能混用版本归因。暂无证据定位到 NF 的具体漏释放点。

**EditMode 专项（2026-12-13）。** [T025 主树在线联验](T025-p004-binding-cue-bridge.md) 串行覆盖 `PersistentAllocation` 16/16（`PersistentAllocationEcsTests` 6、`PersistentAllocationGasTests` 10，`Logs/T025-1213-final.xml`）。这不是独立进程的退出清理采样，不能排除泄漏，警告仍未归属。批处理退出调查暂停。每项分别指定 1 或 10 轮，轮内重新创建、释放宿主。采样只在用例内开启 `NativeLeakDetectionMode.EnabledWithStackTrace`，在 `finally` 恢复并核对原值，不需手改偏好；勿与其他创建 World 或调整采样模式的操作并行。

| 分组 | 方法 | 每轮检查 |
|---|---|---|
| 纯 World | `PersistentAllocationEcsTests.PureWorld` | 只创建和释放 `LeakControl`，释放后 `IsCreated` 为假 |
| 不创建 NF World | `PersistentAllocationGasTests.ConfigOnly` | Config 缺失引用诊断，World 序号不增长 |
| ECS 基础 | `PersistentAllocationEcsTests.CarrierWorld` | 复用键控属性集用例，不装战斗扩展 |
| 战斗基础 | `PersistentAllocationEcsTests.BattleWorld` | 创建并启用 ASC；宿主关闭后 World 失效，标签表原安全句柄从有效变为抛出 `ObjectDisposedException` |
| 官方配置 | `PersistentAllocationGasTests.Attributes` | 本体、覆盖分别验证 GAS 属性发布 |
| 技能执行 | `PersistentAllocationGasTests.Timeline` | 本体、覆盖分别验证授予、时间轴、效果和 Cue |

除 `ConfigOnly` 外均要求 `World.NextSequenceNumber` 增长；所有组都要求 `World.All` 成员恢复原状。官方表测试程序集不直接引用 Entities，按公开属性反射取快照。标签表探针依赖 Collections 2.5.7 的 `m_Safety` 和集合安全检查，只检查句柄，不访问释放后的内存。句柄失效不证明其他容器均已释放，开启采样也不强制 Unity 当场输出分配栈。

若警告仅在清理时输出，在线测试通过不算排除。待允许独立采集后，每组单独进程、每次只跑一个参数组合。逐组保存 XML、含清理阶段的完整日志和每条未释放分配栈，按分配 API 与首个业务调用点归组，比较基线和重复轮次。若仅全套复现，按原 XML 顺序二分用例集并保留必要前置用例。对指向 NF 的栈，在分配点与对应释放点按 World 序号、实体和容器字段核对配对；必须能复现宿主销毁后仍未配对，才据此补回归并修复。只有汇总数字或栈仅显示 Entities 内部时保留未归属。

两个涉及 Config 的项目均使用 `com.code-philosophy.luban@061314200e` 缓存副本作为本地包。GAS 宿主另复制 `Tools/ConfigDataPacks`、`Tools/Luban`、`Tools/Luban.Agent`，使用 Python `3.14.5` 和本机 .NET 8 运行时。本组仅验证本地包与源码组合，未验证远程发布、Player 或手动菜单操作。

另据 [G008](../guides/G008-config-data-packs.md) 与 [R005](../requirements/R005-luban-ai-toolchain.md)，本地 UPM 空项目 `NFupm-1213a` 的 Config 48/48，进程 360.07 秒超时，完整脚本未签收。另跑 GAS.Config 常规 19 通过（官方 9、探针 10），唯一跳过项 Explicit 单跑 1/1，两次进程均退出 0。跨机器未验。

## 首切历史结果

基线 `a2cbd4e`，独立工作树，Windows Unity `2022.3.62f2c1`。实现及接入步骤见[实现记录](../implementations/gas-config-onboarding-official.md)。

| 场景 | 实测 |
|---|---|
| 从不存在的目录创建 | 创建 10 文件；手改清单并移除一个覆盖工作簿后重跑，只补 1 件，保留 9 件；再跑创建 0 件，清单和已存在工作簿字节未变。创建 API 不调用 Python。 |
| 校验、生成官方空表 | 显式 Editor 测试通过：使用带空格的输入和输出路径，通过 Editor 工具分别执行源校验、生成、`--check`；六份表 JSON 均为 `[]`。 |
| 真实 Excel 进生产 GAS | 本体等级 3、HP 125.5；同键覆盖后新角色等级 7、HP 240.5。两个角色均读到未覆盖的 Mana 64；`EndFrame` 后回执未完成、已发布 Carrier 数不变，下一次 `TryBeginFrame` 才公开 Carrier 和属性。启动后安装被拒绝。 |
| 坏 ASC 引用 | Excel 中覆盖后的 ASC 找不到目标，官方映射拒绝并产生 `RowNotFound`；结构化诊断精确定位源表、行、列和目标表及键。 |
| 目标属性集废除 | 内存数据包对比：保留有效明细却废除其目标集，映射拒绝并产生 `RowVoided`，定位到首条相关明细。 |

全量 EditMode **657 通过、0 失败、1 跳过**（跳过的是依赖本机 Python/.NET 的显式 Editor 工具试验）；单独用该用例的全名过滤，**1/1 通过**。初次编译缺 ECS 显式引用且 `PackageInfo` 类型歧义，修正后才获得上述结果。日志与 NUnit XML 在本工作树 `Logs/gas-config-official-regression.*`、`Logs/gas-config-official-editor-tool.*`。未运行 PlayMode、Player、独立 UPM 安装或 Editor 菜单手工点击；Editor 测试运行菜单委托的同一实现。

真实表夹具的生成清单（18 个自管文件）也通过独立校验，正常覆盖 schema 经 `diff` 判定兼容：

```bash
python -I Tools/ConfigDataPacks/config_data_packs.py generate Tools/GasConfigOfficialFixture/config-pack.json --output-root Assets/Tests/GasConfigOfficial --check
```

```bash
python -I Tools/ConfigDataPacks/config_data_packs.py diff Tools/GasConfigOfficialFixture/luban.conf Tools/GasConfigOfficialFixture/Overlay/luban.conf
```
