# P005 Content 生产实现记录

## 开工范围与原行为

- 按 P005 实施 M1、M2 和实测需要触发的 M3 生产修正；M4 不实施。生产会话只改本文件、Content 与参考宿主必要文件；编辑器、编译、测试、验收由独立会话负责。
- 原 `LocalizationCatalog.Format` 先 `Get`，再无条件格式化；`Get` 虽记录当前语言的缺失，但合法缺失键里的花括号仍被误当成模板。命中时沿现有语言链与 .NET 格式化规则处理。
- `LocalPackRuntime` 已能按计划调度且在故障时逆序补偿，但它不定义项目业务会话的发布边界。`TableModel` 只接受一个同 ID 来源，不能逐 Data Part 注册。`ReplaceSource` 会替换整个来源的同语言贡献，不能用于独立 Text Part。
- 参考宿主选址：现有 `Assets/ConfigDemo`、`NexusFramework.Config.Demo` 程序集，保持 Config/Core 演示代码与宿主同层；不改默认启动路径或把 Demo 引入发布包。

## M1：查询缺失与格式化分离

文件：`Assets/NexusFramework.Content/Localization/LocalizationCatalog.cs`，修改 `LocalizationCatalog`。`Get(key)` 返回当前语言链中的有效文本或调用 `RecordMissing(key)`；`Format(key, args)` 走同一查询链，只对命中的文本执行现有 `string.Format(text, args)`；`RecordMissing(key)` 将 `(key, Language)` 放入已有去重集合并返回原键。未命中时不读取参数，不抛模板异常；命中时参数/模板异常及格式文化不变。`TryGet`、`Has`、`TryResolve` 仍不写缺失记录；`DrainMissing` 仍读后清空。

移交 `content-test`：普通缺失键、合法 `{0}` 和 `{name}` 缺失键、重复 Get/Format 去重、语言回退命中和真实非法模板。生产侧未执行验证。

独立验证回传（Unity 2022.3.62f2c1、Win64、隔离 Assets EditMode）：`0db5221` 旧源配新测试为 **9/11**，两个失败分别为 `core:ui.{0}` 被替换成 `core:ui.Player`、`core:ui.{name}` 抛 `FormatException`。仅替换生产 `LocalizationCatalog.cs` 后，同一 `LocalizationCatalogTests` 夹具 **11/11**；包括真实模板错误、格式区域性、回退、缺失去重和无记录查询。红绿两轮的 XML 均已写完，但独立验证会话随后清理滞留进程；不将测试日志的声明退出码记为实际进程退出码。证据来自独立验证会话的 `m1-red` / `m1-green` XML 与日志，不代表 M2/M3 通过。

## M2.a：Demo 装配入口与输入形状

文件：`Assets/ConfigDemo/LocalContentDemoBindings.cs`、其 `.meta`、`NexusFramework.Config.Demo.asmdef`。仅已有 Demo 向 SDK、Runtime、本地化与 Config 宽表适配新增引用，不改变发布边界。

- `LocalContentDemoBindings` 将资源、数据、译表和服务绑定按 `(Pack, Key)` 隔离；目标表和业务引用由包 ID 索引。绑定由调用方配置，首次启动时消费，不做文件操作或全局登记。`Trace` 预留阶段观察与抛错入口，不传待发布会话。
- `LocalContentDemoDataPart` 构造时复制表声明并借用既有数据源；由宿主仅在来源启用时检查空绑定、重复/无效声明。`LocalContentDemoTextPart` 构造时复制行与列列表，不清洗非法输入；`LocalContentDemoTextRow` 构造时复制列值，`Get(column)` 查原列名、缺列返回空引用。重复键保留给适配器检查，不由字典静默覆盖。
- `LocalContentDemoReference` 的构造保存物品表/键与标签表；`LocalContentDemoItemRow` 构造保存只读标签外键和上限；`LocalContentDemoTextKeyRow` 只靠其 Config 行键提供有效性。`ILocalContentLabelService.FormatLabel(text)` 是 Core Utility 的单赢家显示转换契约。
- 已向 `content-test` 提前交接宿主、会话与输入签名；此批可按数据形状准备夹具，M2 生产宿主尚未落盘，不声明可联验。待测：未启用缺绑定放行、来源级绑定隔离、单目标宽表键/列校验、译表输入拷贝与最终跨表键路径。

## M2.b：批次宿主及 Data、Text、Core 装配

文件：`Assets/ConfigDemo/LocalContentDemoHost.cs` 及其 `.meta`。无 Config、SDK 或 Runtime 契约改动。

| 类型与方法 | 输入、输出、状态和补偿 |
|---|---|
| `LocalContentDemoHost` 构造 / `Start` / `Stop` / `SetLanguage` | 构造规范化资源根与默认语言，不开文件；`Start` 将启用序列和本地预检惰性交给 Runtime，退出时释放启动输入，成功只更新 `Current` 引用；`Stop` 先撤销公开引用，再交给 Runtime 逆序释放。非 Stopped 的重复启动由原实例拒绝，包括 Faulted；空启用不创建架构。`SetLanguage` 更新默认之外的宿主偏好和当前目录，转换期间拒绝改语言。 |
| `Batch` 构造 / `CaptureEnabled` / `ValidateBindings` / `CheckServiceBindings` / `ReleaseStartupInputs` | 构造保存阶段回调；在 Runtime Validate 枚举阶段记录启用 ID、建立 Data 汇总、检查绑定及引用需要的服务。不调用服务工厂、不打开文件，未启用不检查；版本、依赖、服务冲突及活跃译表目标仍由 SDK 编排器裁决。预检通过才建立只读资源宿主。`ReleaseStartupInputs` 在 Start 返回前丢弃借用的绑定和数据路由。 |
| `Batch.Prepare` / `SelectService` / `ReleaseService` | 前者仅创建操作，Resource 交给 `LocalResourceHost`；后两者收集/反向移除计划选出的工厂和有序扩展，不重复注册或释放 Core 实例。 |
| `Batch.InitializeArchitecture` / `ReleaseArchitecture` | 首个业务步负责：先保存私有架构所有权，再以借用流读第一行（`leaveOpen`），最后初始化并建立宽表适配器与查询对象。清理先断开宿主引用，再 `Dispose` 关闭 Core；因步骤排在 Resource 之后，回收时 Core 在文件关闭之前。Core 半途失败也进入清理，异常交给 Runtime 继续补偿。 |
| `Batch.MountData` / `DataPlan.Collect`、构造 / `PartDataSource` 构造、`Load` | 同包全部表以真实 `DataPackId` / `Priority` 生成一份 `DataPackEntry`，仅首 Data Part 登记。缺表声明、缺数据源、重复名在预检拒绝；相同源直接复用，异源才按表转发现有接口且不拥有源。收集任一失败表并含包、归属 Part、表名与 Config 诊断码。Config 可以局部提交，整个失败批次仍不可见，不逐包反登记。 |
| `Batch.MountText` / `ReleaseText` | Data 完成后给适配器绑定目标 Config 有效行，在 `${packId}:${partKey}` 注册本 Part，并保存 `WideTableResult`。错目标键、重复键、非法列映射一律转步骤失败；孤儿/待检查目标仅保留诊断。撤销只移除本表 ID 与报告。 |
| `Batch.Resolve` | 读取最终物品表、使用 Config 引用入口查标签行，最后 `TryResolve` 文本；必需项缺失中止。成功保留 `TextHit` 及 Core 赢家加有序扩展生成的启动标签快照。 |
| `Step` 构造 / `Apply` / `Dispose` | 创建纯步骤描述；Apply 在潜在部分完成前登记撤销归属。首业务步独占架构，首 Start 步独占订阅；Resolve 清自身份结果、Text 清自身份译表；Dispose 保证即使本步清理失败仍尝试关闭其拥有的 Core。 |
| `TextRows` 构造 / `Contains` / `IsVoid` / `Get` / `TryGet` / `CopyRowsTo` | 只读宽表输入适配器，借用行序列；查首个匹配，无废除语义；复制时清空缓冲后保留次序及重复键，由既有适配器检查。 |
| `LocalContentDemoSession` 构造 / `GetTable` / `SetLanguage` | 借用当前架构查询及只读诊断视图；不公开表注册器、Core 实例或文件句柄。运行中读活目录，`ResolvedText` / `DisplayLabels` 是启动快照；不可跨停机继续使用旧查询。 |
| `LocalContentDemoArchitecture` 构造 / `RegisterComponents` / `FormatLabel` | 创建批次自己的真实 TableModel、观察组件与扩展聚合；在冻结前调用唯一赢家工厂、注册单赢家 Utility 和单聚合 Service。`FormatLabel` 通过真实 Core 契约查询赢家及聚合，不在初始化阶段解析业务。 |
| `LabelExtensions` 构造 / `OnInit` / `OnDeinit` / `Apply` | 持有按计划次序收集的扩展数组；初始化不读取文本，解析时顺序执行，停机清委托。 |
| `LanguageObserver` 构造 / `OnInit` / `OnDeinit` / `Subscribe` / `Unsubscribe` / `OnLanguageChanged` | Core 组件持有本批目录；Init 记录事件但不读数据。实际订阅在第一 Start 步建立，变更增加计数；退订先解绑再通知，OnDeinit 兜底。可注入订阅后、Core 初始化和清理失败，允许 Runtime 标记 Faulted。 |

移交 `content-test`：入口签名按 M2.a；新增 `Current.DisplayLabels`。Trace 顺序/故障点 `core.init`、`data:<packId>`（每次实际登记一次）、`text:<tableId>`、`resolve:<packId>`、`subscribe`、`start:<packId>`、`unsubscribe`、`core.deinit`。生产侧未执行验证。

独立 Assets/EditMode 回传：Unity 2022.3.62f2c1 隔离主树的 `assets-m2-v2.xml` 为 **134/134**，其中 `LocalContentDemoHostTests` **19/19**，覆盖两 Data Part、兄弟译表、Core 初始化/清理与资源顺序、失败不发布、Faulted 与同 ID 重启。另含 Runtime 11、旧集成 5、标识矩阵 36、Config 48、Localization 11、宽表适配 4 项。首轮仅测试代码所用的 `Assert.Multiple` 不兼容，由验证方在测试侧修复；未改生产代码。Runner 日志声明退出 0，但外层进程退出清理滞留；以已完成 XML 计数，不记为实际正常退出。独立 Core 夹具回传已归入 M3。

## M2.c：可显式启动的真实三包示例

文件：`Assets/ConfigDemo/LocalContentDemoSample.cs`、`LocalContentData/Potion.txt`、`LocalContentData/{core,demo.dlc,demo.patch}/*.json` 及相邻 `.meta`。不修改现有 Demo 场景或自动启动入口。以 `Assets/ConfigDemo/LocalContentData` 的实际文件系统路径为 `root`；Player 侧由调用者把该目录作为文件部署，不假设 Unity 自动打包可访问的散文件。

```csharp
var host = new LocalContentDemoHost(root);
var catalog = LocalContentDemoSample.CreateCatalog();
var bindings = LocalContentDemoSample.CreateBindings(root);
var report = host.Start(catalog, LocalContentDemoSample.DefaultEnabled, bindings);
// 使用 report 和 host.Current；完成后 host.Stop()。
```

- `LocalContentDemoSample.CreateCatalog()` 提供 Core、DLC 和补丁三包计划。Core 和 DLC 各两个 Data Part；补丁覆盖 Core 物品行，并提供两张发往 Core 的独立译表。`CreateBindings(root, trace)` 按 `(Pack, Part)` 装配受信路径、一个真实 `FileDataPackSource`、声明、表覆盖、赢家工厂、扩展及引用。根参数非法抛出，配置文件内容只在启动阶段加载及验证。
- `DecodeItem(row)` 产出不可变物品字段，`DecodeTextKey(row)` 产出仅按键定位的标签标记；二者将结构验证留给 Config。`Translations(name, rows)` 建立每来源、每目标的英文/法文列映射，`Translation(key, english, french)` 构造行，不转换空文本。`PrefixLabelService` 构造保存前缀，`Init` / `Deinit` 不持有外部资源，Core 设置/撤销 `Initialized`；`FormatLabel(text)` 只有在真实 Core 在役时才可调用。
- 移交 `content-test`：默认启用三包时 Core 物品 `Limit` 为 20、原始 `TextHit` 来自 `demo.patch:demo.names`，显示为 `[Patch] Large Potion [DLC] [Local]`，另一个补丁译表 `demo.patch:demo.extra` 独立存在。法语时补丁名空值回退 Core 法语词；资源内容为 `Potion`。Stop 后仅 `core` 重启时数量 10、文本及服务回到底层，DLC 行和补丁报告不残留。以上是待测预期，不是运行结果。

## M2.d：预检与清理边界收紧

文件：`Assets/ConfigDemo/LocalContentDemoHost.cs`、`LocalContentDemoBindings.cs`；公共签名、Trace 标签及样例数据不变。

- `Start`、`Batch.CaptureEnabled`、`ValidateBindings`：共享一份 Runtime 开始后才求值的启用快照；不依赖 Runtime 对两路输入的遍历顺序，原输入只枚举一次。`LocalContentDemoBindings` 明示借用期不得修改；未增加全量副本。
- `Batch.Prepare`：只有 `Mount/Resource` 委托给 `LocalResourceHost`，保持装饰边界。`ReleaseStartupInputs` 将启动观测回调与路由一同释放；停机观测由 Core 的 `LanguageObserver` 持有并负责退订。
- `Step.Dispose`：若本步撤销失败，仍清理持有的架构；若两者均抛错，合并两个清理原因，仍由 Runtime 继续清理其他操作。独立验证已覆盖启用序列单遍、运行时重入拒绝、Start 失败与退订回滚失败共同报告但文件仍可独占打开，以及 Stop 中 Core 清理失败仍继续释放文件。未单独注入同一步 `Dispose` 内自身撤销与所属 Core 清理同时抛错的分支，不把上述用例等同于该分支的直接覆盖。

## M3：生产接收边界

Demo 直接引用宽表适配，独立安装只验发布包自身；示例未进入 Core/Content/Config 发布包。已提供可供 Player 冒烟调用的纯代码入口和可部署本地文件，不增加自动启动、发布版本或安装项目。Assets/EditMode、干净 UPM、Player、标识一致性和多来源基线由 `content-test` 执行并记录。暂无编号缺陷，不预先改包契约、调整标识规则或做性能优化。M4 无测量触发，不实施。

独立验证先行回传：Unity 2022.3.62f2c1 干净 UPM 宿主以本地 `file:` 安装。仅 Core + Content 为 **23/23**，实际进程退出 0，已编译及已加载清单均不含 Config、宽表适配程序集及适配测试；加 Config 与本地 Luban 1.2.0 为 **27/27**，`NF_CONFIG_AVAILABLE` 由 Version Defines 启用，4 项真实宽表链路通过。联装组完成 XML 及日志统计后进程滞留，由验证方结束自有进程，不计为实际进程退出 0。证据为验证会话报告的 `upm-without-config.*` 和 `upm-with-config.*`；结论限于本地安装矩阵，不代表 Git URL 发布或 M3 全部验收。

独立 Player 冒烟回传：在干净 Core + Content + Config 本地 UPM 宿主加入生产 `LocalContentDemo*` 与 `StreamingAssets` 样例目录，以 Unity 2022.3.62f2c1 构建 **Windows x64 / Mono**。验证方报告构建、以 `-batchmode -nographics` 运行均实际退出 0；`player-run.log` 含 `P005_PLAYER_SMOKE_PASS`。覆盖真实文件、两个 Config 表、服务赢家及有序扩展、第二译表身份、法语回退、停机撤销以及仅 `core` 重启。证据为验证会话的 `player-build.*`、`player-run.*`；结论限于该源码快照与单一平台后端，不涉及发行标签或 IL2CPP。

独立 Core Assets/EditMode 回传：`core-regression.xml` 为 **68/68**，验证方报告实际退出 0。覆盖架构组合 44 项、工厂 ID 8 项、载体命名空间 3 项、延迟关停 10 项、载体标签生命周期 2 项、多架构隔离 1 项；未触发 Core 生产修正。

独立多来源首轮基线：`multi-source-perf.xml` 为 **1/1**（27 个样本，验证方报告实际退出 0）。固定 10 万互斥键、8 语言，1／10／50 个来源各取 3 样本，整批启动分别为 **134–160 ms／1.22–1.26 s／5.51–5.59 s**；50 来源中逐表目录登记累计 **5.507–5.587 s**。这组能定位当前合成负载的主要时间开销，不能替代真实项目的冷启动与内存预算。Mono 的 `GC.GetAllocatedBytesForCurrentThread()` 每个样本均返回 0，标为计数不可用，不当作无分配。XML 的逐步堆高水位、常驻采样也不等同于真实分配峰值。生产侧未改目录构建、发布或索引算法。

独立分离测量回传：`multi-source-perf-final.xml` 和 `multi-source-alloc.xml` 各通过 **1/1**，验证方报告均实际退出 0。50 来源互斥键整批启动 **4.705–4.821 s**、逐表目录登记中位 **4.729 s**；高重叠 **2.640–2.665 s**，稀疏语言 **0.956–1.144 s**。以已校准的 Unity Profiler `GC Allocated In Frame` 另采分配：50 来源互斥键启动累计约 **1,959.72 MiB**，最重的一次表登记累计约 **99.18 MiB**，均不是峰值或单个对象大小；计时组的最大逐步采样堆高水位约 **509 MiB**，只是下界。初始输入常驻估算因出现负值弃用，最终改为单独计量输入构造的累计分配。

**评审后最终独立验收**以 [T028 验证记录](../tests/T028-content-verification.md) 的最终表为准。`assets-reviewed.xml` 单轮 **202/202**，实际退出 0；补强每 Part 数据源归属、预检不调用服务工厂的断言。此前的 134 项主树专项、68 项 Core 回归及 `assets-final.xml` 同一集合不重复计数。干净 UPM 和 Windows x64 / Mono Player 的各自边界不变。验证方在最终运行后核对 `ConfigDemo`、Content、Core、Config 和 Tests 源码，与 `assets-reviewed` 快照一致；M1 与 M2.b–d 的交接验收对应此生产实现。

评审后计时与 Profiler 分配（`multi-source-perf-reviewed.xml`、`multi-source-alloc-reviewed.xml`）各 **1/1**，实际退出 0。计时区间不含堆采样，稀疏语言的回退命中与直接命中分别报告，重载会实际更新译文。50 个互斥来源启动 **4.71–4.79 s**，目录登记中位 **4,736.70 ms**；输入构造累计 **155.60 MiB**，与目录启动累计 **1,959.14 MiB** 分开计量，最重单表登记累计 **99.18 MiB**。单次内存采样的堆高水位下界 **500.59 MiB**、常驻增量 **59.07 MiB**，瞬时峰值未测。未收到编号生产缺陷；Editor 合成负载已定位逐表发布热点，但尚无真实项目预算，未达到 M4 开工门槛。

Player 性能补测（非 M4 实施）：Unity 2022.3.62f2c1 / Windows x64 Mono 非 Development 构建与五个独立样例 Player 均实际退出 0。三包样例从 `StreamingAssets` 读实际文件并运行生产宿主；`Host.Start` 为 **129.31–132.93 ms**、中位 **131.31 ms**，含清单、绑定和宿主构造中位 **172.24 ms**。文本挂接窗口中位 **22.09 ms**，含适配与调度，不等于 `ReplaceTable` 专项；GC 后托管增量中位 **0.20 MiB**，包含样例会话与可达输入，不是即时峰值。该测量未清空系统文件缓存，不作为冷盘或用户生产数据。

Player 补测完整结果：Release 与 Development 两次构建、43 个独立 Player 进程均实际退出 0（5 个 Release Demo、27 个 Release 合成矩阵样本、1 个 Release 计数器校准探针、10 个 Development 分配样本）。Release 合成矩阵的 50 个互斥来源启动中位 **4.90 s**，其中实际 `ReplaceTable` 累计中位 **4.88 s**；完全重叠 **2.68 s**，稀疏语言 **1.19 s**。合成输入由内存生成，不含业务 Core、Config 或文件读取。Release 分配计数器未通过校准，不报告其分配量；独立 Development 轮校准成功，同一互斥组的目录累计分配 **1,959.08 MiB**，不是瞬时峰值或常驻量。详见[独立验证记录的 Player 性能基线](../tests/T028-content-verification.md#m4-前置证据windows-x64-mono-player-性能基线2026-12-14)。没有真实生产负载或预算可据以立项，未启动 M4；该补测未产生生产回修。

## M2.e：提交前审查 R1–R4

范围仅参考宿主 `LocalContentDemoHost.cs`、`LocalContentDemoBindings.cs`，及本实现记录；公共签名、Core、SDK、Localization 与 M4 均不改。原宿主可能发布被业务回调关停的 Core（R1），以接口类型返回实际可变目录（R2），允许语言事件内重入切换或停机（R3），也未在注册前拒绝多个批次取得同一标签 Utility（R4）。已有 R1–R4 以前的验证结果不覆盖本批，复验由独立测试会话执行。

**R2/R3 已移交。** `LocalContentDemoSession` 构造时为每批创建一个私有 `TextReader` 并通过原 `Text` 属性暴露；内部 `SetLanguage` 仍变更目录。`TextReader` 构造借用当前目录读接口，`Language` 与 `DefaultLanguage` 读同一可变状态，`LanguageChanged` 的 add/remove 直连原同步事件；`Get` / `TryGet` / `Has` / `Format` / `TryResolve` 分别转发原查询，保留缺失记录、模板异常、回退与来源。门面对象不实现注册器，不复制数据，也不公开可强转的实际目录。独立测试中的旧 Catalog 强转已通知验证方替换，不在生产侧改测试。

`LocalContentDemoHost.SetLanguage` 在改变偏好前检查重入，设置语言后保护整次同步通知，`finally` 清除标记；订阅者异常仍传播，已切换的语言及宿主偏好不回滚。通知期间的 `Stop` 在撤回 `Current` 之前抛 `InvalidOperationException`，不调用 Runtime、不返回 `PackReport`；嵌套 `SetLanguage` 同样同步抛出。待测：读取及事件语义、门面无法强转、嵌套拒绝时 `Current` 不变、订阅者抛错后可再次显式切换/停机。

**R1/R4 已移交。** `Batch.InitializeArchitecture` 在 Core `Initialize` 返回后先检查可用性，成功才组装会话；`MountData`、`MountText` 在外部源/译表回调完成且原诊断正常时检查，才继续报告或通知。`Batch.Resolve` 等 `FormatLabel` 成功再记录译文命中及 UI 标签；`LocalContentDemoArchitecture.FormatLabel` 先执行赢家，检查可用才继续；`LabelExtensions.Apply` 捕获调用前的 Core 所有者，在每次扩展正常返回后检查，不再执行失效 Core 上的后续扩展。`EnsureStartupReady` 要求 `State == Initialized` 且不等待关停，否则抛出含实际状态的异常。`Step.Apply` 在订阅回调后先检查一次、所有业务步骤末尾再检查，确保包括最后一次 Start 观察回调在内的失效均由原 Runtime 步骤捕获并逆序撤销；原回调、Config 或译表自身的异常没有被替换，不在成功返回后做补救。

`LocalContentDemoBindings.LabelServices` 明示工厂提交未初始化、未挂接、独占实例。`LocalContentDemoArchitecture.RegisterComponents` 在 IOC 注册前调用 `ClaimLabelService`：弱键表按引用而非自定义相等性保存占用，先原子取得占用，再读可能执行外部代码的 `Initialized` 和架构属性；拒绝已在途、在役或挂接的实例，不往第二个 IOC 写入。`Batch.ReleaseArchitecture` 保持先断开私有会话、向 Runtime 保留清理内层原因，改用 `DisposeBatch`；后者先按 Core 规则清理，成功才释放占用，失败则不允许其他批次复用仍可达的实例。弱键不延长故障实例寿命，也不修改通用 Core。待测：Resolve 与最终 Start 回调同步关停后不发布、根因及逆序清理、共享实例的原宿主状态、初始化期间跨宿主重入、成功停机后重新取得占用。独立旧版红测（Unity 2022.3.62f2c1、隔离 Assets）已回传：`r1-r4-red.xml` 共 7 例，**6 例预期失败、1 例原本已通过**（监听抛错传播及后续调用对照），验证方报告实际退出 2。旧版在标签转换及最后一个 Start 回调关停后仍报成功；公开读接口可强转目录；嵌套切换使后续监听先收到嵌套事件；第二宿主对已运行或正处于 Init 的同一实例均误报成功。生产侧未运行编译/测试。

稳定生产快照绿测：`r1-r4-green-host.xml` **26/26**（7 项审查复验与原宿主 19 项），最终 `r1-r4-green-all.xml` **209/209**，按用例完整名核对原 202 项无缺，仅新增 7 项，宿主夹具已包含、不重复计数。R4 两个共享时点（在役及 `Init` 期间）均拒绝第二宿主；第一批只清理一次，成功后第二宿主可取得同一实例。两轮绿测 XML 均已写完，Unity 日志声明测试退出 0；隔离 Editor 分别在外层关停等待 205/125 秒后超时终止，不计为实际退出 0。契约红测 `r1-r4-contract-red.*` 实际退出 2，和首轮红测同为 6 个预期失败、1 个对照通过。

