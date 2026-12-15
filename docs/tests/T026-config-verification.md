# T026 Config 独立验证

关联：[P006 规划](../plans/P006-config-hardening-and-extension.md) · [I022 实现记录](../implementations/I022-config-implementation.md)。

基线：`config-v0.1.0-pre.1`（`0db522115da52cc6fba3781442bf8598dce71511`，也是开始验证时的 HEAD）。候选为工作树稳定批次快照，不创建或移动标签。本机证据位于 `Logs/P006/`（Git 忽略），`*.command.json` 记录实际参数；Unity 的 NUnit XML、Editor 日志和 OS 进程退出分列，不以一种替代另一种。

## M0：旧版复现

环境：Windows 10 x64 Build 19045、Unity `2022.3.62f2c1`（`92e6e6be66dc`）、Python `3.14.5`、.NET SDK `10.0.300`。`unity pipeline list` 能看到项目登记但无可达端口，`unity command editor_status --project-path D:/Work/Unity/NexusFramework` 报无实例；使用隔离 Unity batch，不打开或改写共享工程。生产源码按标签 `git archive`，只加入验证夹具；旧源码联装使用锁定 Luban Git 提交 `061314200e2f03307c4d90b448e1de7b85431905` 对应缓存及 Test Framework `1.4.6` / NUnit `2.0.3`，这不等同干净 Git UPM。

```bash
Unity.exe -batchmode -nographics -projectPath Logs/P006/old-assets -runTests -testPlatform EditMode -assemblyNames NexusFramework.Config.Tests -testResults Logs/P006/m0-file-red-v2.xml -logFile Logs/P006/m0-file-red-v2.log
```

| 批次 | 结果与可复核证据 |
|---|---|
| Unity Config EditMode（File 对照） | `m0-file-red-v2.xml`：86 项，64 通过、22 预期失败、0 跳过。明确复现：三项重复成员未在加载边界拦截（含转义等名和嵌套对象）；六项 UTF-8/16/32 非法序列被替换后到达列校验；六项舍入或非零下溢仍覆盖已有整数；一项词法合法极大数字失去数值身份；六项合法 BOM 编码组合的字符串内 U+FEFF 丢失。尾随根、错误转义、控制字符、非数组根和正常整数对照已通过。Editor 记 `Exiting with code 2 (Failed)`；外层 `subprocess` 等待 360 秒后超时，实际 OS 退出码未取得。首次夹具用了本项目 NUnit 未提供的 `Assert.Multiple`，Unity 编译退出 1（`m0-file-red.log`）；修正后才计红灯。 |
| Unity Config EditMode（协调器、旧 reader 与查询诊断） | `python -I Logs/P006/run_unity.py m0-model-red Logs/P006/old-model -runTests -testPlatform EditMode -testFilter TableModelTests`；XML 35 通过、5 预期失败、0 跳过。旧 `IsClosing`、`ProtectExecution` 回调成功重入；护域内排队关闭仍受理；十万行旧 reader 保留原字典；两种错误引用类型仅记录一条，整组诊断共 3 条而非 4 条。两例协调器抛异常后重试与既有关闭顺序通过。Editor 宣称退出 2；OS 进程在写完 XML 后滞留，runner 240 秒超时退出 124。 |
| Python / 真实 Excel 与 Luban | `python -I Logs/P006/old-assets/Tools/ConfigDataPacks/test_config_data_packs.py -v`，退出 1；4 项旧对照通过，新增一项下 6 个预期失败子例。`core:Item.tonic`、`com.unknown:item.tonic`、`core:item.absent` 都被 `generate`（0）写入输出；`--check`（2）仅发现陈旧输出，没有定位原始无效键。日志 `m0-python-red.log`。 |
| 远端标签（只读） | `git ls-remote --tags origin 'refs/tags/config*' 'refs/tags/core-v2.2.0*' 'refs/tags/gas-v2.2.0*'`，退出 0。三个已发布标签都解引用到 `0db5221`；无候选 Config 标签。见 `remote-tags.log`；这里只验证标签解析，不算 Unity Git 安装。 |

历史十万行对照仅取 [T016](T016-config-player-probes.md) 的既有口径，不记入本次端到端输入或 Player 验收。

## M1–M3：候选批次

- 首次冻结候选于 `candidate-assets`，`m1-m3-candidate.sha256` 记录采集的生产、测试与配置。真实 Unity 导入拒绝 `DataPackInput.cs.meta` 的 GUID，因此类未编译，报 CS0246/CS0103 并退出 1。该轮未出测试 XML；已反馈编码会话。
- 修正生产 `DataPackInput.cs.meta` / `README.md.meta` 和夹具 meta 后重跑：`python -I Logs/P006/run_unity.py m1-m3-candidate-v2 Logs/P006/candidate-assets -runTests -testPlatform EditMode -assemblyNames NexusFramework.Config.Tests`。快照为上一轮加 `m1-m3-meta-v2.sha256` 三份 meta。Unity XML **95 通过、0 失败、0 跳过**；Editor 报 0，OS 进程在写完 XML 后滞留，runner 超时 124。包括 File 六种编码、真实 Resources 字符层、默认/外部/无协调器宿主、拒绝隔离、22 个共享矩阵场景、十万行旧 reader 与类型诊断。
- `python -X utf8 -I Tools/ConfigDataPacks/test_config_data_packs.py -v` 退出 0：**6/6**，包括真实模板 `generate`/`--check`、真实 Excel 三类输入的失败和 C#/JSON/所有权清单字节不变、22 例预检矩阵、异常时恢复和手写文件保护。日志 `m2-python-green.log`。矩阵 [P006RowKeyContract.json](../../Assets/Tests/ConfigDataPacks/Editor/Resources/P006RowKeyContract.json) 同时由独立 Config EditMode 消费：Python 检查每来源导出保持原样、按包/表/行/键拒绝；C# 检查运行时诊断及最终行。两边的行号显示分别从一与零开始。

- 首轮有效 Config EditMode 之后另加真实物品／效果用同一导出的三源对照，以及包校验器回归，计入下方源码联装复跑。
- 独立 .NET（不是 Unity）：`dotnet build Logs/P006/dotnet/P006.Input.csproj -p:SourceSnapshot=<old-assets|candidate-assets> -o Logs/P006/dotnet/out-<快照>`，两次编译均退出 0、0 警告/错误。再用 `dotnet Logs/P006/dotnet/out-<快照>/P006.Input.dll`，旧程 **2 通过／3 失败**、退出 2；候选 **5/5**、退出 0。失败是转义等名重复、非法 UTF-8、字符串内 BOM；精确指数值通过，两版在 .NET 10 均把极大指数识别为数字（与旧 Mono 行为不同）。只编译实际 File/文本入口与固定 Luban SimpleJSON；未执行的 Resources/定位使用探针替身，不作为 Unity、整包登记或离线 UPM 编译的替代。见 `dotnet-*-build.log`、`dotnet-*-run.log`。
- 合法旧产物对照：先分别用旧／候选 `config_data_packs.py init` 创建隔离模板，两者运行 `generate --output-root <隔离输出>`，候选再次 `generate --check`，最后 `diff -rq Logs/P006/old-generated Logs/P006/candidate-generated`。整串退出 0，实际目录共 **7 个文件**，旧／候选 C#、JSON、所有权清单逐字节一致。

## M4：联装和发布门禁

### Unity 源码联装

同一隔离 Editor 工程 `src-integration` 携带 Core、Config、ECS、GAS、Content、Config Demo、现有 `csc.rsp` 与选定测试；Packages 锁定为本机已有版本 (`Addressables 1.22.3`)，不复用 Library。首轮临时工程漏 ParticleSystem 内置模块导致 CS1069/退出 1，补全主工程内置模块声明后，`m4-src-edit-v2` 的真实 **50/50**（GAS 正式 10、Content 宿主 27、Localization 11、物品与效果 2）通过，OS 退出 0。新增 `DuplicateJsonMembersAbortTheBatchAndRestoreOriginalSourceOrder` 通过：业务批次拒绝发布、读视图空、资源释放、原来源顺序重建并读取最终值 `20`。

- 最终源码联装：`python -I Logs/P006/run_unity.py m4-src-edit-final2 Logs/P006/src-integration -runTests -testPlatform EditMode -testFilter 'NexusFramework.Config.Tests;GasConfigOfficialTests;LocalContentDemoHostTests;LocalizationCatalogTests'`，**146/146、0 跳过、OS 退出 0**（Config 96、包校验 2、GAS 10、Content 27、Localization 11）。测试原先按默认 Assembly-CSharp-Editor 查找工具，首轮 144/145；改为直接引用实际 `NexusFrameworkValidation` asmdef 后复测通过。最终同时验证物品／效果正式导出的 Resources、File、Memory 三源等价。
- `PackageValidator.ValidateAll()` 真实执行。声明 `com.code-philosophy.luban` 时 `Luban.Runtime` 不告警，移去依赖后仍报告该程序集所属包，未知引用照常拦截。全量校验仍有 **6 条**非 Config/Luban 问题：All、Content 各缺 README/CHANGELOG，GAS.Config 与 LocalizationForConfig 两个原有可选适配被当作未声明引用。见 `m4-src-edit-final2.log` 的 `Package validation reported 6 diagnostics.`，不把专项断言通过记为全仓校验通过。
- 离线编译（不启动 Editor，不运行测试）：用 `Editor/Data/NetCoreRuntime/dotnet.exe` 运行同版 Unity `Editor/Data/DotNetSdkRoslyn/csc.dll @<rsp>`，复用已生成的 Editor 目标源码、引用与定义，仅改输出到 `offline-bin/`。`NexusFramework.Config` 与 `NexusFramework.Config.Addressables` 均退出 **0**。这是独立 Roslyn 编译、使用已生成的 Unity 引用，不是干净 UPM 或独立 .NET 串行执行；精确参数见 `offline-*.command.json`、`offline-*.rsp` 与日志。
- PlayMode：`python -I Logs/P006/run_unity.py m4-src-play Logs/P006/src-integration -runTests -testPlatform PlayMode -testFilter 'ConfigDemoPlayModeTests;AddressablesDataPackSourceTests'`。NUnit XML **7/7**，含 Demo 场景和 6 项本地 Catalog。枚举成功、加载失败、严格文本失败、主动释放与释放期间回调路径；真实 AssetBundle／TextAsset 句柄经独立 witness 验证。Unity 内部报退出 0，OS 进程 runner 超时 124。
- 清单工具：`python -X utf8 -I Tools/test_generate_upm_manifest.py -v` 首轮退出 1，**7/10**，三例因本地 Config 暂升 `pre.2` 而 All／Inventory 精确依赖 `pre.1`。保留严格检查并恢复**在研清单** `0.1.0-pre.1` 后，`m4-upm-manifest-v2.log` **10/10**，退出 0。拟发布 `pre.2` **未发布、未签收**，不能把在研源码称为同号已发布标签。对照脚本、Unity 及 Player 中实际 Config `.cs` 快照与当前生产源码字节一致；Player 和早期源码测试先于版本回退，未将其用于最终清单断言。

### 干净 UPM：本地与远端分账

本地组合各建新工程，只复制包快照到 `Local/`，按 `file:../Local/<包名>` 解析；配置保留实际 manifest 和 `packages-lock.json`（`source: local`、无 Git hash）。不复用主工程 `Library` 或 `csc.rsp`；仅复制指定测试与正式样例夹具。Luban 从锁定提交 `061314200e2f03307c4d90b448e1de7b85431905` 对应的本地缓存复制，包版本 `1.2.0`，Core `2.2.0`、Config 在研工作版本 `0.1.0-pre.1`。每组的 Editor 内部状态以 XML 计，退出阶段单独按 `*.status.json` 计。

| 独立工程与运行批次 | NUnit XML / 验证内容 | OS 退出 |
|---|---|---|
| `file-config-final` / `m4-file-config-final` | **1/1**，`GitUpmProbe` 仅 Core + Config + Luban，真实 File 类型化读表，无 GAS/ECS/Content/Addressables | Unity 内部报 0；runner 240 秒超时 124 |
| `file-addr` / `m4-file-addr` | **6/6**，额外本地安装 `com.unity.addressables` **1.22.3**、独立编译可选程序集，真 Catalog 成功／坏输入及释放 | Unity 内部报 0；runner 240 秒超时 124 |
| `file-full` / `m4-file-full` | **11/11**，真实 GAS 正式 10 项 + 联装程序集断言；GAS.Config 和 LocalizationForConfig 自动启用，无工程定义注入 | Unity 内部报 0；runner 240 秒超时 124 |
| `file-noconfig` / `m4-file-noconfig` | **1/1**，Core/ECS/GAS/Content 可编译，Config/Luban 和两个适配程序集不存在 | Unity 内部报 0；runner 240 秒超时 124 |

命令统一为 `python -I Logs/P006/run_unity.py <批次> Logs/P006/<工程> -runTests -testPlatform <EditMode|PlayMode> -testFilter <夹具>`；真实引擎参数见每批 `*.command.json`。`m4-file-config` 曾先验证早期 `pre.2` 工作树，其 1/1 的结果仅作早期对照。

**Git UPM 未验证。** 全新的 `git-upm` 工程仅放烟测与 Git 声明，启动 Unity 的调用因 `Untrusted Code Integration` 策略未执行，无 Unity 锁文件或进程退出码。候选没有 Git 标签，无法按发布方式验收；不使用 file 证据替代。已发布 Git URL 的标签查询仅在 M0 验证：

```text
https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework#core-v2.2.0
https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework.Config#config-v0.1.0-pre.1
https://github.com/focus-creative-games/luban_unity.git#061314200e2f03307c4d90b448e1de7b85431905
```

### Windows x64 Mono Player 冒烟与性能

Windows 10 Pro Build 19045、Intel i5-4440 3.10GHz（4 核／4 逻辑核）、Unity `2022.3.62f2c1`，非 Development。旧版标签源与候选快照用同一 Demo 场景和基准夹具。两组实际构建 `-buildTarget Win64 -executeMethod P006PlayerBuild.Build` 均 `Succeeded errors=0`、OS **0**（`m4-player-*-build-v2`），首次没有显式引用 Config 不自动引用的 asmdef，编译失败；确认第二轮包含探针。两组 Player 真实 `-nf-config-verify` 冒烟均 **0**，`NF_CONFIG_DEMO_PASS` 各报告 3 行、`24 / 6 / 8` 和 `AlreadyRegistered` / `WrongRowType`。本轮不含 IL2CPP、其他平台、远程 Catalog。

复跑入口：`python -X utf8 -I Logs/P006/player_perf.py run native`；构建与每个 Player 的实际命令均有 `*.command.json` 或 `*.status.json`。每版每场景 **100,000 输入行**，3 个新进程冷样本及同一热进程 1 次预热、5 次正式样本（总 **40 个**性能进程、**80 个**有效样本，全部退出 0；另有两次冒烟）。冷是进程冷启动，不清 Windows 磁盘缓存。主线程先分开测 I/O 解码、文本解析、纯登记、查询，再实际走一次 File 源登记；File 端到端数值为缓存已暖，不混入含 `GC` 或查询时间。持有每轮读视图，发布后释放输入，再测 GC 后常驻和关闭；GC 不用作正确性断言。Windows 父进程 PSAPI 每约 15ms 读取进程峰值，Mono 内层 `Process.PeakWorkingSet64` 返回 0，未纳入结论。进程峰值覆盖整次探针，热样本共享一个进程峰值，不是五个独立峰值。原始样本、输入与共用源码证据见 `m4-perf-summary-v2.json`、`m4-perf-*-v2.{jsonl,status.json,log}`、`m4-perf-inputs.sha256`。

表中每格 `旧 → 候选`，时延为五个正式热样本中位数，单位 ms。两个实现的所有冷热样本均逐键确认数值、废除／缺行并校验一致后才比较。

| 100,000 行输入 | 有效/总行/查询和/失败表 | I/O | 解析 | 纯登记 | 查询 | File 端到端 |
|---|---|---:|---:|---:|---:|---:|
| 单源单表 | 100000 / 100000 / 4999950000 / 0 | 14.63 → 8.18 | 330.45 → 210.95 | 311.07 → 313.26 | 30.02 → 30.06 | 654.03 → 526.23 |
| 双源双表不重叠 | 100000 / 100000 / 1249950000 / 0 | 17.53 → 15.84 | 326.69 → 216.39 | 304.40 → 310.12 | 31.34 → 31.25 | 655.22 → 543.16 |
| 100% 覆盖 | 50000 / 50000 / 6249975000 / 0 | 20.61 → 11.34 | 320.17 → 205.19 | 335.04 → 327.56 | 14.68 → 15.31 | 667.71 → 546.11 |
| 同级废除后恢复 | 50000 / 62500 / 2968725000 / 0 | 21.15 → 11.98 | 328.06 → 208.90 | 328.02 → 324.80 | 18.03 → 17.76 | 672.35 → 541.82 |
| 第二表尾随内容加载失败 | 50000 / 50000 / 1249975000 / 1 | 19.58 → 11.14 | 187.08 → 211.43 | 153.56 → 149.56 | 14.93 → 14.77 | 357.77 → 377.19 |

| 输入 | 冷 File 端到端中位 ms | 热进程峰值工作集 MiB | 热进程峰值提交 MiB | 主线程阶段托管采样峰值 MiB | 五轮持有旧 reader、关闭后常驻增长 MiB |
|---|---:|---:|---:|---:|---:|
| 单源 | 661.54 → 524.84 | 204.25 → 182.58 | 266.78 → 239.22 | 121.17 → 104.63 | 16.738 → 0.043 |
| 双源双表 | 660.39 → 529.20 | 198.67 → 174.86 | 263.19 → 231.56 | 116.61 → 104.53 | 16.164 → 0.000 |
| 覆盖 | 686.39 → 553.59 | 176.35 → 171.75 | 243.81 → 228.49 | 95.33 → 88.01 | 8.137 → 0.031 |
| 废除恢复 | 671.82 → 543.50 | 175.09 → 168.28 | 231.57 → 224.90 | 97.66 → 91.12 | 8.090 → 0.027 |
| 失败 | 368.21 → 378.62 | 150.84 → 154.11 | 212.67 → 221.44 | 66.04 → 84.28 | 13.426 → 0.004 |

正常路径热 File 总时延下降约 **17%–20%**，查表／纯登记变化小。尾随失败场景热时延增加约 **5.4%**，托管阶段峰值多 **18.24 MiB**：旧两阶段校验在建节点之前已扫描并拒绝尾随内容，候选单次读取会先构造失效表的大部分节点，之后发现尾随内容并丢弃。两版均拒绝表且保持已发布行，不是错误吞咽；未设硬预算。常驻增长看热窗口首、末轮 GC 后的差值，不当作严格上限。多源冷进程工作集也有波动，不能用热峰值证明每种启动均降内存。十万行直接引用探针单独验证旧字典断开。

### 结论

M0 缺陷可复现，M1–M3 候选功能、M4 的本地功能矩阵和 Windows Mono 已实跑；**不签收发布**，干净 Git UPM、全量包校验与无滞留的 CI 退出仍未完整闭合。E 扩展未触发，不实施；未提交、未创建或推送标签。
