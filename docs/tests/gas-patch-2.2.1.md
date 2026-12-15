# GAS 2.2.1 / ECS 0.2.0-pre.2 候选补丁验证

2026-12-15，Windows 10，Unity `2022.3.62f2c1`。**候选源码专项回归、清单测试、三包及五包安装、Win64 Mono Player 业务链通过。正式全包校验未通过：基线和补丁均返回相同的 10 条诊断，补丁新增 0 条。** 新版本尚未提交，本次验证的是候选目录内容，不是新版本 Git 标签。

## 验证输入

从 `git archive 4d6eae64dacbabc48712ff78dec899fe68fe275c Assets Packages ProjectSettings Tools` 导出 `archive/`。复制为 `source/`，仅叠加以下八个文件：

- `Assets/NexusFramework.GAS/{package.json,README.md,CHANGELOG.md}`
- `Assets/NexusFramework.ECS/{package.json,README.md,CHANGELOG.md}`
- `Assets/NexusFramework.All/package.json`
- `Tools/test_generate_upm_manifest.py`

两份快照各 2500 个文件，路径集合相同，逐文件 SHA-256 差异仅上述八项；未混入工作区其他 Config、Content、校验器或测试改动。安装后再次比对 `source/` 的原始 NF 包文件，未发现指纹变化。Core 保持 `2.2.0`，GAS 精确依赖 ECS `0.2.0-pre.2`；All 保持 `0.1.0-pre.1`，只更新 GAS、ECS 两处精确依赖。

证据根目录为本机 Git 忽略的 `Logs/GasPatch221/`。输入清单为 `archive.sha256.json`、`source.sha256.json`。各批次的 `.command.json`、`.log`、`.status.json` 分别记录完整参数、日志与逐进程退出码，测试批次另有 `patch-edit.xml`。专项和校验工程预置先前隔离工程的 `Library/PackageCache` 副本；三组 UPM 消费工程均从无 Library、无锁文件状态启动。只在隔离工程运行 Unity，未改主工程设置或生产代码，未提交、打标签、推送或发布。

## 专项及依赖清单

```bash
Unity.exe -batchmode -projectPath <source> -job-worker-count 2 -runTests -testPlatform EditMode -testFilter 'NexusFramework.GAS.Tests;NexusFramework.ECS.Tests;GasConfigOfficialTests;LubanConfigLoaderGeneratorTests;NexusFramework.GasConfigOnboarding.Tests' -testResults <patch-edit.xml> -logFile <patch-edit.log>
```

`patch-edit`：**365 通过、0 失败、0 跳过、0 不确定**，NUnit 38.05 秒，Editor 自然退出 0。按程序集为 `NexusFramework.Tests` 287、ECS 62、官方表格 12、配置接入 4；前者已含生产回归 100、Emberheart 7、Luban 生成器 13、JSON 工作流 4，不重复累加。

```bash
python -I Logs/GasPatch221/source/Tools/test_generate_upm_manifest.py -v
```

`manifest`：10/10，退出 0。包括 All 六项精确依赖、GAS 传递依赖、固定 Luban、Inventory 缺失和冲突拒绝。未实际安装 All 或 Inventory。

## 正式包校验：失败，未新增诊断

`check-base` 与 `check-patch` 分别按原始和候选指纹构建独立工程。仅在隔离工程 `Assets/Editor/NexusFrameworkValidation/` 加入同一 `ValidationProbe.cs`，直接调用基线 [PackageValidator.ValidateAll](../../Assets/Editor/NexusFrameworkValidation/PackageValidator.cs#L67)，不调用显示对话框的菜单，不重写 README。探针逐条保存返回值，非空列表显式请求 `EditorApplication.Exit(2)`。

```bash
Unity.exe -batchmode -projectPath <check-base或check-patch> -job-worker-count 2 -buildTarget Win64 -executeMethod ValidationProbe.Run -quit -logFile <批次.log>
```

两次 Editor **均退出 2，均未强制终止**。外层对照脚本成功执行不等于包校验通过。`check-base.log:31433` 和 `check-patch.log:31469` 均为 `NF_VALIDATION_COUNT 10`。两份 `validation.txt` 逐字节相同，SHA-256 均为 `1b33892b124ebc0c721a79ef2650aaabb449ad091921c57e34182f7e7aeabc1b`。

| 数量 | 既有诊断 | 归因 |
|---:|---|---|
| 6 | All、Config、Content 分别缺 README 和 CHANGELOG | 基线已缺，All 的版本依赖修改未新增文档诊断。没有借用未提交的 Config 文档。 |
| 2 | Config 主程序集及 `NexusFramework.Config.Addressables` 均无法识别 `Luban.Runtime` | 基线校验器按 Assets 下 asmdef 建索引，未识别外部 UPM 程序集。Config 清单已声明 `com.code-philosophy.luban` 1.2.0，不能据此认定依赖包缺失。 |
| 2 | `NexusFramework.LocalizationForConfig` 与 `NexusFramework.GAS.Config` 引用未在各自包清单声明为硬依赖的 `NexusFramework.Config` | 两者用 `versionDefines` + `NF_CONFIG_AVAILABLE` 启用可选集成；基线校验器照常检查程序集引用。GAS 确有一条既有诊断，非本次新增。三包与五包实测分别验证了该 GAS 适配的关闭和启用。 |

ECS 无诊断；GAS/ECS 新版本号、CHANGELOG 条目和 GAS 对 ECS 的依赖没有新增错误。校验器不等同精确依赖版本测试，版本另由清单测试和实际 UPM 解析核对。

## 干净工程安装与发布快照

沿用 `Logs/GasRelease` 的独立 `PackageProbe`、`PackageProbeBuild`，五包额外复用 `ReleaseChain` 与 `ReleaseFixture.asmdef`。五包的生成行和 22 个基础/覆盖表文件重新取自本次 `archive/Assets/Tests/GasConfigOfficial`，不取工作区。三个工程均读取 `Packages/packages-lock.json` 并交叉比对实际安装的 `package.json` 及各依赖字段，摘要为同名 `.resolved.json`。

```bash
Unity.exe -batchmode -projectPath <干净工程> -job-worker-count 2 -buildTarget Win64 -executeMethod PackageProbeBuild.Verify -quit -logFile <批次.log>
```

| 批次 | 安装源及版本 | 结果 |
|---|---|---|
| `git-three` | 三项均 `source=git`。Core 取本地 `core-v2.2.0`；ECS、GAS 按本地 `git+file:///…/.git?path=/Assets/<包目录>#4d6eae64dacbabc48712ff78dec899fe68fe275c` 安装 | 退出 0。已提交运行时代码可用，但锁定的是旧元数据 ECS `0.2.0-pre.1`、GAS `2.2.0`，不是候选版本。 |
| `patch-three` | Core 同上；ECS `0.2.0-pre.2`、GAS `2.2.1` 分别由隔离 `source/Assets/` 包目录 `file:` 安装，锁文件为 `local` | 退出 0。GAS 依赖精确指向新 ECS；不编译 Config 或 GAS.Config。 |
| `patch-five` | 同候选三包，加本地 Git `config-v0.1.0-pre.1`、Luban `1.2.0` 的固定缓存 `com.code-philosophy.luban@061314200e`（`local`） | `Build` 内先执行 `Verify`，退出 0。编译 Config 及 GAS.Config，后续真实构建通过。 |

Core 和已发布 Config 的 Git 锁文件哈希均为 `0db522115da52cc6fba3781442bf8598dce71511`。三个工程都验证了提交创建请求、封帧后旧快照载体总数仍为 0、下一次开帧回执成功且发布一个六级角色；见 `git-three.log:10405`、`patch-three.log:10394`、`patch-five.log:10784`。

## Win64 Mono Player

```bash
Unity.exe -batchmode -projectPath <patch-five> -job-worker-count 2 -buildTarget Win64 -executeMethod PackageProbeBuild.Build -quit -logFile <patch-five.log>
```

```bash
ReleaseProbe.exe -batchmode -nographics -logFile <patch-player.log>
```

`patch-five.log:15084`：`GAS_BUILD result=Succeeded errors=0`，非开发版 Win64 Mono，构建进程自然退出 0。`patch-player` 实际启动，2.31 秒自然退出 0，`patch-player.log:82–86`：

- 基础包与覆盖包分别经 `FileDataPackSource`、`TableModel`、`GasTableConfiguration.ReadCombat` 和 `InstallDuringInitialization` 进入两个生产宿主。验证角色等级 3 / 7、初始标签、时间轴触发前法力 64 和未播放 Cue；第 2 帧法力分别为 53 / 48，各一次激活和 Cue。
- 两个宿主的角色数字 ID 相同。相同 JSON 技能键在 A 上取 `float:6`、法力降至 48；释放 A 后，B 取 `owner`、法力降至 43。末行业务标记为 `NF_RELEASE_CHAIN_PASS`。

本轮未运行全仓无筛选、Explicit、独立 PlayMode、IL2CPP 或其他平台，历史结果另见[上一轮发布验证](gas-release-verification.md)。没有创建候选提交、模拟标签或公开版本，故未核验新版本全 Git 来源安装、GitHub HTTPS 下载或发布后标签。不能把 `git-three` 的旧清单结果与候选 `file:` 结果合称为新版本 Git 安装通过。
