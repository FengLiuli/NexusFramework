# GAS 运行时加固：发布验证

2026-12-15，Windows 10 Pro 19045，Unity `2022.3.62f2c1 (92e6e6be66dc)`、Entities `1.3.15`、Test Framework `1.4.6`。结论：**默认回归、独立 Explicit、两组本地 Git UPM 安装、Win64 Mono 真实业务链通过。** GitHub HTTPS 直接安装和 IL2CPP 尚未验证。内置表现资源还有可复现的旧问题，见末节；本次不宣称修复，也未发布、提交或推送。

## 快照和证据

- 主工程 `unity pipeline list` 可达，`unity command editor_status --project-path D:/Work/Unity/NexusFramework` 显示 ready、未播放。未对它执行刷新、构建、退出、修改设置或运行测试。所有批次都用独立 `-projectPath`。本轮只修改一项过期测试及本记录，不改生产代码。
- 在 `0db522115da52cc6fba3781442bf8598dce71511` 上，复制**当前工作区**完整 `Assets/`、`Packages/`、`ProjectSettings/`、`Tools/` 到 `Logs/GasRelease/source`，包括未提交的配套 Config 和 Content。初始 2555 个文件指纹见 `input.sha256`，全量工程仅预置 `Library/PackageCache` 副本。首轮失败后只同步下文的一份测试，指纹见 `revised-test.sha256`。复测后比对隔离工程的 Assets、Tools C# 与共享树文件内容，无差异。
- 以下批次名相对本机 Git 忽略目录 `Logs/GasRelease/`。`<批次>.command.json` 是实际参数，`.log` 是 Unity 日志，`.stdout.txt` 保留标准输出，`.status.json` 记录起始时间、PID、耗时、`forced`、`processExit`、`runnerExit`、测试结果等。NUnit 批次另有 `.xml`。`environment.json`、`run.py`、各工程与夹具保留在同一目录，不是发行包的一部分。表中退出码为该进程本身，不是串行命令最后一项的退出码。重复批次不累计。

## 无筛选回归及 Explicit

```bash
Unity.exe -batchmode -projectPath <source> -logFile <批次>.log -job-worker-count 2 -runTests -testPlatform <EditMode或PlayMode> -testResults <批次>.xml
```

| 批次 | 用例范围 | 通过 / 失败 / 跳过 / 不确定 | 进程与说明 |
|---|---|---|---|
| `all-edit` | EditMode 无筛选，初始工作区 | 937 / 1 / 3 / 0 | 自然退出 2；下述旧断言失败。 |
| `full-edit-v2` | EditMode 无筛选，仅更新旧断言 | **938 / 0 / 3 / 0** | 自然退出 0，测试 438.42 秒、进程 497.68 秒。941 项含三个 Explicit，亦含 Addressables 包的一条示例用例。 |
| `all-play` | PlayMode 无筛选，初始工作区 | 7 / 0 / 0 / 0 | 自然退出 0；Addressables 6，Config Demo 1。 |
| `full-play-v2` | PlayMode 无筛选，复测 | 无 XML，不能判为通过 | 日志末行 `:264` 是 ILPP ConfigurePostProcessors 返回，未出现运行测试标记，1204.74 秒后 runner 强制终止，124。 |
| `full-play-v3` | PlayMode 无筛选，重新启动 | **7 / 0 / 0 / 0** | 自然退出 0，进程 37.87 秒；两个程序集均被发现。 |

唯一默认失败为 [GasConfigOnboardingTests.SameHostRegistrationAfterInitializeDoesNotInstallConfiguredAttributes](../../Assets/Tests/GasConfigOnboarding/GasConfigOnboardingTests.cs#L71)。原测试在初始化后调用 `Install`，还期待可以创建缺属性的七级角色；实际 `ConfigModel.RegisterAttrSetDef` 抛 `InvalidOperationException: Battle attribute sets are fixed at startup.`。按启动时锁定目录、缺引用不得建根的既有生产契约，测试改为检查抛错、模型无部分写入、单独登记引用缺失集合的 ASC 后建角被拒且跨帧总数不变。未删用例、未修改生产行为。该组最终 4/4。

**三个 Explicit 分开运行**：对上述 EditMode 命令追加 `-testFilter <完整名>`。逐项匹配 `full-edit-v2.xml` 中的跳过全名，均为 1 通过 / 0 失败 / 0 跳过 / 0 不确定，进程均自然退出 0。它们不计入 938 项，也不把三次执行称作一次无跳过的全量。

| 批次 | 完整名 | NUnit 秒 |
|---|---|---:|
| `explicit-gas` | `NexusFramework.GasConfigOfficial.Tests.GasConfigOfficialTests.EditorToolsValidateAndGenerateEmptyProject` | 10.08 |
| `explicit-content-timing` | `NexusFramework.ContentPacks.Tests.ContentStartupPerformanceTests.RecordLocalPackStartupAndCatalogCosts` | 62.61 |
| `explicit-content-alloc` | `NexusFramework.ContentPacks.Tests.ContentStartupPerformanceTests.RecordLocalPackManagedAllocations` | 28.19 |

性能两例单独按顺序跑，不据此设新预算。GAS 空表生成在第一轮执行，后续更改的是另一程序集的断言。

## 上轮 124 与正常退出复验

[上轮验收](gas-runtime-hardening.md) 的 `Logs/Hardening/final.xml` 完整，日志显示测试完成、内部返回 0，末尾停在 `Cleanup mono`，runner 124。**内部完成标记不证明进程已退出**。本轮 runner 逐进程等待、关闭标准输入、重定向输出，指定两个 Job Worker，使用独立工程和独立日志，测试总上限 1200 秒，发现测试结束标记后再留约 155 秒。没有 `-quit` 抢先中止测试。若超时强制终止，则 `forced=true`、`processExit=null`，另记终止码和外层 124。

使用上轮完全相同的筛选 `-testFilter 'NexusFramework.GAS.Tests;NexusFramework.ECS.Tests;GasConfigOfficialTests;LubanConfigLoaderGeneratorTests'`：

- `shutdown-repeat`：361 / 0 / 0 / 0；内部完成约 72.17 秒，进程 74.05 秒自然退出 0。
- `shutdown-repeat-2`：361 / 0 / 0 / 0；内部完成约 56.19 秒，进程 57.95 秒自然退出 0。

两次均 `forced=false`，已复现正常退出，并非只延长超时后强杀。工作区快照、runner 与执行环境均有变化，未证明上轮卡住的唯一原因。本轮两次强制终止分别发生在 PlayMode 运行前、Win64 构建中，与上轮完整 XML 后的滞留不同。不同隔离工程曾并行执行；不能仅凭日志把超时归因于并发。

## 正式基线与候选 Git UPM

```bash
git ls-remote --tags origin 'refs/tags/core-v2.2.0*' 'refs/tags/ecs-v0.2.0-pre.1*' 'refs/tags/gas-v2.2.0*' 'refs/tags/config-v0.1.0-pre.1*'
```

`published-refs.txt`：只读远程查询成功，四个已发布标签及其解引用共八个对象值与本地逐项一致，均指向 `0db522115da52cc6fba3781442bf8598dce71511`。**包含远程 Git 源的 Unity 安装执行请求被权限拦截，未从 GitHub HTTPS 直接安装**。`remote-three` / `remote-five` 只准备了清单，不作通过证据。正式版改用已核实的本地 Git 标签，只验证版本内容与 Git 子路径机制，不覆盖远端传输、认证或第三方网络可达性。

每组独立建立一个无 Library、无锁文件的工程，只有版本、清单和检查夹具等必要输入。三包为 Core + ECS + GAS；五包另加 Config + Luban。两组五包的 Luban 均为既有固定提交缓存 `com.code-philosophy.luban@061314200e`，`source=local`，不计作 Git 下载。每个 NF 包分别声明 `git+file:///.../.git?path=/Assets/<目录>#<正式标签>` 或 `git+file:///.../candidate.git?path=/Assets/<目录>#probe-<正式标签>`。候选由独立裸库 `candidate.git` 导入 771 个工作区包文件，逐文件核对快照 SHA-256，另设临时 refs，详见 `local-refs.txt`；未向主仓写提交或标签，未推送。

```bash
Unity.exe -batchmode -projectPath <独立工程> -logFile <批次>.log -job-worker-count 2 -buildTarget Win64 -executeMethod PackageProbeBuild.Verify -quit
```

| 工程 / 批次 | `Packages/packages-lock.json` 核验 | 执行结果 |
|---|---|---|
| `baseline-three` / `baseline-three` | 3 个 NF 包全部 `source=git`、`hash=0db5221…` | 自然退出 0；不含 Config 及适配程序集，发布 1 个六级角色。 |
| `baseline-five` / `baseline-five` | 4 个 NF 包同正式提交 | 自然退出 0；包含 Config 及适配程序集，发布 1 个六级角色。 |
| `local-three` / `fixture-three` | 3 个 NF 包全部 `source=git`、`hash=edc4561bb0367c29466aee67816b24e2efe2d474` | 自然退出 0；不含 Config 及适配程序集，发布 1 个六级角色。 |
| `local-five` / `fixture-five`、`fixture-five-retry` | 4 个 NF 包同候选临时提交 | `Build` 内先执行 `Verify`。首次安装及建角成功，构建阶段超时；原工程重试成功，见下节。 |

正式与候选使用相同名称、版本号的包，必须按锁文件哈希区分。没有本次候选公开标签，不能把正式版 Git 结果当作新代码已发布。

## Win64 Mono：真实技能和配置

`environment.json`：本机存在通用 `Data/il2cpp` 目录，但 WindowsStandaloneSupport 的 Variations 只有 Mono，`vswhere` 查询 x86/x64 VC 工具返回空数组，默认 Windows Kits/10 目录不存在。**未执行 IL2CPP**，未安装软件或更改主工程后端。以下构建为非开发版 Win64 Mono。

```bash
Unity.exe -batchmode -projectPath <local-five> -logFile <构建日志> -job-worker-count 2 -buildTarget Win64 -executeMethod PackageProbeBuild.Build -quit
```

```bash
ReleaseProbe.exe -batchmode -nographics -logFile <player-retry.log>
```

`fixture-five.log` 首次已核对程序集、角色发布，但日志停在 Player 文件复制阶段，runner 首次构建预算 550 秒，实测 607.35 秒后强制结束，124，未运行这次不完整产物。重试扩大构建预算至 1200 秒，`fixture-five-retry.log:706` 为 `GAS_BUILD result=Succeeded errors=0`，153.77 秒自然退出 0。`player-retry.status.json` 为 2.26 秒自然退出 0。

独立夹具 `local-five/Assets/Runtime/ReleaseChain.cs` 复用 `Assets/Tests/GasConfigOfficial/Generated` 行类型与 `MapCombat` / `Overlay` 映射，将 11 张基础表和 11 张覆盖表放入 `StreamingAssets/DataPacks`。不是只检查程序集存在：在实际 Player 中经 `FileDataPackSource`、`TableModel`、`GasTableConfiguration.ReadCombat` 和 `InstallDuringInitialization` 分别启动两个角色数字 ID 相同的宿主。检查等级 3/7、初始标签、授予和事件，时间轴触发前法力 64、Cue 未触发；第 2 帧经 Task、捕获器、MMC 和 Cue 后，基础包法力 53、覆盖包 48，各 1 次技能成功和 1 次 Cue。再经两个宿主默认 JSON 加载器解析同键 `release.probe.skill` 的不同实现与输入；A 实际读取 `float:6`、扣费至 48，释放 A 后 B 读取 `owner`、扣费至 43。`player-retry.log:82–86` 有四条业务记录和 `NF_RELEASE_CHAIN_PASS`。这是独立探针，不是仓库 PlayMode 用例，也不代表验证了 IL2CPP 裁剪或完整场景 Player。

## 附加观察：内置音效和 Prefab

独立三包工程的 `Assets/PresentationTests/CueReleaseObservations.cs` 与真实资源仅存于本地隔离夹具；不混入默认回归。`observation-assets` 由 `ObservationAssets.Create` 创建带子节点粒子系统的 Prefab，另使用两个不同音频文件。生产 `GASArchitecture`、`ConfCueOnTick` 经真实效果和绑定驱动，按 `-testPlatform PlayMode -testFilter CueReleaseObservations` 运行。候选和正式版夹具 SHA-256 均为 `603fcd19b74c1d3fbd52fab237dd9962863ed8af3c0bab7ed2414401ee9db61c`。

- `observation-play` 首轮 0 通过 / 3 失败，退出 2。两个 Prefab 用例假设父节点已经绑定，实际 `childCount=0`，未触达回收断言。后续改为通过运行中 `MCCue` 取得实际 `CueMountPrefab.Instance`，独立记录挂载情况再检查销毁，不把未挂载误判为已回收。
- `observation-v2`（候选）及 `observation-baseline`（正式标签）均 **1 通过 / 2 失败 / 0 跳过 / 0 不确定**，自然退出 2。`OrdinaryPrefabRootIsReclaimed` 通过：通常的 `None` 动作下关闭宿主、等待 1 秒后根与粒子均消失。两组 `FollowHost` 默认开启时均记录 `parentIsHost=False`、`mountIsHost=False`，即使普通回收通过也不代表挂载正确。
- `ChildParticleDestroyReclaimsPrefabRoot` 失败：`ParticleSystemStopAction.Destroy` 时仅子节点粒子消失，关闭后 1 秒根仍存活；`observation-v2.log:727,751,970,994`。`SharedSourceKeepsSecondCueWhenFirstIsDispelled` 失败：同一个外部 AudioSource 上依次启动循环 A、B，按资产标签仅驱散 A，B 的 clip 仍为 `ToneB` 但 `isPlaying` 由 true 变 false；`observation-v2.log:1216,1240`。不是声卡主观听感测试。

两条失败和默认挂载异常在正式基线也存在，**按本次运行时加固的新增回归门槛列为已知观察项**，不是新增回归，也不是“表现层全部通过”。若发行承诺共用音源互不干扰、跟随挂载或粒子根完整回收，这些能力尚不满足承诺。此次仅复现，不改生产实现。
