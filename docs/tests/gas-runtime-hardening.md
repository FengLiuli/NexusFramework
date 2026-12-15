# GAS 2.2.0 运行时加固独立验证

## 宿主、基线与证据

2026-12-14，Windows 10 Pro 19045，Unity `2022.3.62f2c1 (92e6e6be66dc)`，Entities `1.3.15`，Test Framework `1.4.6`。`unity pipeline list` 只见 NexusFramework 登记，无可达服务；`unity command editor_status` 报没有可达实例。改用独立 `-projectPath` 批处理，保留图形设备；未更改共享工程配置。`git archive 0db5221 Assets Packages ProjectSettings Tools` 解至 `Logs/Hardening/baseline.9MfKU8`，仅复用 `Library/PackageCache` 的副本，不复用编译产物。后续批次在此隔离工程上按检查点叠加生产及测试源。原始证据位于本地 `Logs/Hardening/`，批次名分别加 `.xml`、`.log`、`.command.json`（完整参数）；基线有 `.exit.txt`，其余批次另存 `.status.json`、`.sources.sha256`。通过/失败/跳过按 NUnit XML，工具或进程状态另列；批次重叠不相加。

```bash
Unity.exe -batchmode -projectPath <隔离工程> -runTests -testPlatform EditMode -testFilter '<筛选>' -testResults <批次>.xml -logFile <批次>.log
```

`baseline`：筛选 `NexusFramework.GAS.Tests;NexusFramework.ECS.Tests;GasConfigOfficialTests;LubanConfigLoaderGeneratorTests;LocalContentDemoHostTests`，进程 0，311 通过 / 0 失败 / 0 跳过 / 0 不确定。含生产回归 53、Emberheart 7、Luban 12、官方表格 10。`LocalContentDemoHostTests` 在该基线不存在，不能按通过计。不是全仓无筛选测试。

## 批次与结果

最终筛选：`NexusFramework.GAS.Tests;NexusFramework.ECS.Tests;GasConfigOfficialTests;LubanConfigLoaderGeneratorTests`。`final.xml` 单轮 **361 通过 / 0 失败 / 0 跳过 / 0 不确定**，28.77 秒，生产回归 100、JSON 工作流 4、ConfigLoader 9、Luban 13、Emberheart 7、官方表格 12。对比同范围基线多 50 个用例。`final.log:99389` 写明 `Test run completed. Exiting with code 0`，随后进程滞留，外层 runner 返回 **124**，不等同于进程正常退出。已核对候选工程与共享树 ECS、GAS、Demo 和所涉测试目录 `.cs` 内容一致。Assets 隔离候选保留基线 NF.Config；另在干净 UPM 宿主验证工作区 Config 联装，不能把两组结果混为同一版本。

| 证据前缀 | 选择与阶段 | 通过 / 失败 / 跳过 | 结果说明 |
|---|---|---|---|
| `p0-red` | 基线加 P0 四组新增方法 | 3 / 12 / 0 | JSON、阻挡与打断、宿主解绑均复现；反例部分通过。 |
| `p0-green` | 首轮三个生产文件 + ProductionGASRegressionTests、ConfigWorkflowTests、ConfigLoaderTests | 74 / 7 / 0 | JSON 与关闭恢复。`p0-green.log:2503,4402` 生产 World 没有 `BTemporaryTag`，取消和结束仍读取旧缓冲。 |
| `p1-first` | 装配、快照新例、表格角色、JSON 工作流、官方表格与生成器 | 47 / 6 / 0 | 四项深拷贝红测：初始参数 4 变 18、MMC 后法力 23 变 16、单授予与初始授予 23 变 11。另两项是运行时抛错后普通根保留，见下文。 |
| `p1-bound` | 生产回归、JSON 工作流、官方表格、生成器、Emberheart | 114 / 13 / 0 | 四项快照恢复；原清理 7、普通根 2、未知正码驱散 1、火球 3。场景日志 `Grant skill 1001 was rejected.`，自定义费用被预检误拒。 |
| `p2-bridge` | 最终筛选，修复费用后 | 348 / 10 / 0 | 火球、双宿主、控制链、延迟效果均过，余 7+2+1。 |
| `p2-more` | 生成加载器、共享 NF.Config 快照、抛错装配与控制链 | 10 / 0 / 0 | 验证普通根的分操作契约，增加独立表格和缺配对诊断。 |
| `final` | 最终筛选，补丁后重跑 | 361 / 0 / 0 | 原 7 项清理和旧驱散反例均按原断言通过；不合并历史结果。 |

表内批次均有完整 XML，均在测试完成后进程滞留，外层 124；P0 等待上限 480 秒，其余批次见完成标记后再留 60 秒。`p1-copy.log`（`BoundAbilityDefinitions` 未齐）、`p2-first.log`（`XParamFiller` 新旧签名并存）是抓到多文件写入中间态的两次编译失败，命令退出 1，无 XML、未执行用例，不计生产缺陷；分别在 `p1-bound`、`p2-bridge` 重新完整编译。每批具体方法列表以同名 `.command.json` 的 `-testFilter` 为准。

## P0：生产激活及关闭

回归使用 `ProductionGASRegressionTests` 的生产 `Host`，通过 `EndFrame(0.125f)`、`TryBeginFrame()` 驱动；回执只检查命令是否执行，另查实体、事件、费用和已发布标签。

- `JsonActivationBlockedTagsRejectOnlyWhileMatchingTagIsHeld` → `JsonConfigLoader.ParseAbility`、`STryActivateAbility.CheckGameplayTagsValidToActivate`。JSON 单/多禁用标签，同标签或子标签；先激活，再取消并施加标签重试，再移除重试。核对 `CAbilityActive`、成功事件和 30 → 23 → 23 → 16 的法力变化。
- `ActiveAbilityBlocksMatchingAssetTagsUntilItEnds`、`AbilityCancellationReclaimsOnlyMatchingAbilityTagSources` → `STryActivateAbility`、`STryCancelAbility`、结束系统。资产标签同名、父查子、子查父、无关、缺资产标签；阻挡者结束再试，打断时验证临时来源和独立同名固定来源。
- `ShutdownUnbindsLivePresentationAfterCueAndAllowsAnotherHostToReuseIt` → `BattleRuntime.Execution.Shutdown`、`SCueDestroy.DestroyCue`。正常和移除回调抛错两路，检查激活/停用/移除/销毁顺序、移除时原对象和解析器、退出后双向映射及 `GASEntityRef`、B 在同一存活对象上实际播放并再次退出。原 `DurationCueTerminatesOnceOnBoundActor` 保留单根、驱散和退出对照。
- `SameTickActivationUsesRemainingMana`、`SameTickImmediateCooldownOnlyBlocksForItsOwnSuccessfulApplication`、`SameTickSharedCooldownUsesItsConfiguredTrigger`、`DispelHandlesEmptyAndNonMatchingFilters`、属性绑定与属性发布旧例在最终批次全部通过。未知正值的旧驱散查询仍是入队且不匹配，不是把未知条件删掉后全匹配。

## P1：四条配置入口与失败边界

- C#：`InvalidAscLeavesNoCarrierAndDoesNotEnableExistingRoot`、`ZeroAscUsesFallbackOnlyWhenItIsNotConfigured` → `GASArchitecture.DescribeAsc`、`BattleRuntime.CanEnable`。未知非零、零等级、缺失属性集/技能/标签、重复属性集直接拒绝，下一帧载体总数不变，已有普通根未部分启用。未配置 0 为一级默认根，注册 0 后以配置为准。有效夹具不再夹带缺失属性集 999，缺费槽测试改用明确的默认根，缺引用保留独立反例。
- `InvalidLogicIsRejectedBeforeCreatingOrGranting`、`ThrowingAbilityDoesNotLeavePartialState`、`DataOnlyAbilityIsDistinctFromMissingManagedLogic` → `CanGrant`、`TryBuildAbility`、`EnableActor`、`SAddGrantedAbility.OnUpdate`、`STryActivateAbility.CanActivateAbility`。未注册、类型错误、无参值、泛型错配、构造签名不符、时间轴缺失和重复声明均不交付技能。抛错验证费用/冷却原型计数、技能实体、根链接、临时标签、激活事件和剩余法力。纯数据技能激活成功，显式损坏的托管逻辑不能激活。
- **非事务边界**：上述创建分支最初要求自定义逻辑构造/注入异常后载体总数不变，实测从 1 变 2。与实现侧核对后将该断言改为检查逐操作回执：已成功创建普通根，随后启用返回 `ValidationFailed`，没有战斗等级、ASC、技能缓冲或遗留技能，测试显式销毁普通根后计数恢复。这里不是生产修复或自动回滚；只保证可预检的未知/非法定义不建根。
- `EffectCommandFreezesNestedMmcButNextSubmissionUsesReplacement`、`QueuedGrantAndCreateUseOriginalNestedCost`、`AbilityInputSnapshotAndInjectionFailuresAreIsolated`、`TimelineCapturesEffectsAndProtectsStartupDefinitions` → `BattleDefinitionCopy`、`ConfigModel`、`BoundAbilityDefinitions`。外部数组/参数和 Getter 结果被改动不污染当前命令；重新注册后新授予采用新费率和新效果。旧时间轴伤害 9、新授予伤害 3；启动后写入属性/标签目录应抛错。
- JSON：`ConfigWorkflowTests.JsonComponentsApplyMagnitudeAndChargeAbilityWithCooldown` 使用宿主目录，20 → 27 → 22，检查冷却标签；禁用标签另见 P0。Luban：`TableAscGrantsMovementAndPublishesConfiguredState` 加载真实 Emberheart 表格，注册的 0 号为三级、有初始属性及移动/转向技能，未知非零不再回落。NF.Config：`MissingGrantedAbilityFromExcelReportsMergedRow`、`MissingReferenceFromExcelReportsMergedRow` 核对源表、源行、列、目标表、目标行及诊断数。四入口按支持的能力分别验收，不等于任意格式都能表达所有运行时组件。C# 预检仅验证拒绝和状态，不代表提供与表格相同的逐字段诊断。

## P2：宿主隔离、桥接及独立构建

`HostTypePairsAreIsolatedDuringExecutionAndShutdown` 4/4。交换两个架构的启动和关闭顺序，在相同 Carrier 数字 ID 下登记同键不同参数/实现的 Ability、Task、Cue、MMC、TargetCatcher。核对宿主 JSON 解析、真实技能输入、任务写入本地记录、捕获自身、MMC 导致不同生命值、持续 Cue 播放，关闭后旧目录失效且幸存方再次执行。自定义 MMC 按 C# 配对装配，JSON 的 MMC 仅验证所支持的 K/B。`GeneratedLoaderResolvesOnlyItsOwnRegistry` 使用真实 cfg 行对照有/无注册的生成加载器，缺配对必须返回空并报告对应 Task/Cue 名称。运行生成器后隔离工程 `LubanConfigLoader.cs` 与共享树 SHA-256 同为 `7c6f97ad448d7ed3cc13829bab80643de0c8d5bbfcb39934073dab6b1cb3c428`。

独立工程 `upm-base` / `upm-config` 初始只有版本、清单和测试探针，无共享 Assets 或 Library。首次 `upm-three` / `upm-five` / `player` 用 P1.3b；用最终 ECS、GAS 包副本覆盖隔离源码后再次执行下列命令，证据分别为 `upm-three-final`、`upm-five-final`、`player-final`，均为进程退出 0。两组 `packages-lock.json` 记录 `local`：Core 2.2.0 + ECS 0.2.0-pre.1 + GAS 2.2.0，后者另加工作区 Config 0.1.0-pre.1 + Luban 1.2.0（缓存 `061314200e`）。

```bash
Unity.exe -batchmode -projectPath <upm-base> -buildTarget Win64 -executeMethod PackageProbeBuild.Verify -quit -logFile <upm-three-final.log>
Unity.exe -batchmode -projectPath <upm-config> -buildTarget Win64 -executeMethod PackageProbeBuild.Build -quit -logFile <upm-five-final.log>
PackageProbe.exe -batchmode -nographics -logFile <player-final.log>
```

`PackageProbeBuild.Verify` 检查 Player 编译程序集及实际创建、发布。三包不含 Config 适配，五包启用适配；两者均 `GAS_PACKAGE_PUBLISHED level=6 carriers=1`。`PackageProbeBuild.Build` 构建空场景 Win64 Mono 非开发版，`GAS_BUILD result=Succeeded errors=0`。Player 真实启动后通过同一发布断言。以上为构建/运行探针，并非额外 NUnit 用例。没有验证远程 Git 安装、IL2CPP、其他平台、Player 中完整火球或真实表格加载；未发布、未改用户工程配置。

## P3：业务验收

- `EmberheartDemoRegressionTests` 7/7。EditMode 驱动 `EnterPlayMode`，加载实际场景并走 `SimulateQ` / `SimulateF1`：自身 HP 500 → 450，MP 200 → 170，敌方不受伤；另验法力不足、冷却到期重放与表格角色。不是物理键盘输入测试。
- `ControlEffectBlocksCastingUntilDispelAndRespectsImmunity` → `SCheckImmunityTags`、技能禁用条件、驱散。两个角色，受控者被阻挡且不扣费；驱散后激活，免疫阻止再次受控，最终法力 16。结合 P0 打断及标签来源回收、已有持续/施加条件用例，未要求新业务接口。
- `GasConfigOfficialTests.MergedGrantRunsTimelineEffectAndCue`、`SharedTableSnapshotIsIndependentAcrossHosts`、`VoidedInitialTagBlocksGrantedAbility` → `GasTableConfiguration.ReadCombat` / `InstallDuringInitialization`。真实基础与覆盖包分别使法力 64 → 53 / 48，时间轴触发前不扣费、触发后一次 Cue；删除初始标签关联后不激活。共用同一表格快照时，关闭已修改本地配置的 A 不影响 B。

范围限制：未做全仓无筛选回归或独立执行 Explicit 空表生成。本轮未单独构造旧 World 的技能阻挡/打断、JSON 空禁用数组及 Luban 中相同名称的多态嵌套捕获器跨宿主对照；不能以生产 World 或其他桥接用例替代这些特定场景。
