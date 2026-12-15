# I022 Config 实现记录

基线：`config-v0.1.0-pre.1` / `0db5221`。按 [P006 规划](../plans/P006-config-hardening-and-extension.md) 实施。本文记录已交接的生产改动；编译、测试、基准和发布门禁结论见 [T026 独立验收](../tests/T026-config-verification.md)。编码未修改生成代码、测试或历史标签。

## M1.1：文本输入保真

- `DataPackDataSources.cs`：`FileDataPackSource.Load(packId, dataName)` 仍先校验 locator、按原路径读取；仅 `FileNotFoundException` / `DirectoryNotFoundException` 返回 CLR `null`，格式及其他 I/O 错误由 `TableModel.RegisterTable` 报告 `LoadFailed`。`ResourcesDataPackSource.Load` 和 Addressables 继续调用共享入口，`MemoryDataPackSource` 未改。
- `DataPackInput.cs`（含 `.meta`）：`ValidateLocator` 仍对非法标识抛 `ArgumentException`；`ReadFileText(path)` 调用 `DetectEncoding(bytes)` 显式选择 UTF-8（含可选 BOM）、UTF-16 LE/BE 或 UTF-32 LE/BE，内部 `Encoding.GetString` 严格解码。字节格式失败抛带路径和偏移的 `FormatException`，包括末尾截断。采用整字节读取确保 EOF 解码；字节数组不进入解析阶段，峰值仍待测。
- `DataPackInput.Parse(input, location)` 经 `JsonReader.ReadDocument/ReadValue/ReadArray/ReadObject` 一次读取原文、检查单根／深度并直接构建 Luban 节点。`ReadObject` 用已解码的精确键检查重复；`ReadString/ReadEscape/ReadHexCodeUnit` 逐字符还原字符串，仅识别最前面一次文档 BOM。`ReadLiteral/Take/SkipWhitespace/HasDigit` 消费固定词、标点、合法空白和数字；`Invalid` 只在失败时计算一基行列，诊断不包含负载。JSON null 保留 `JSONNull`，之后由表层拒绝非数组。
- `ReadNumber/ReadMantissaDigits/ReadExponent` 读取合法数字并统计尾数，`NumberDigits.Add/TryGetInt32` 用首末非零位、小数位数、有限范围的指数推导数学值；只为最多十位的候选求值，不按指数膨胀。精确整数创建原生 `JSONNumber`，使既有 `IsNumber` / `AsInt` 解码可用；其他合法数字用 `NonInt32Number` 保留数值身份和近似读取，`Clone` 保留类型标记。`DataPackRowBinding.Matches` 必先拒绝该标记；Memory／外部现成节点沿用节点的数值校验，不反向猜测原文。

### 交接 B1.1

公开入口：`FileDataPackSource.Load` / `ResourcesDataPackSource.Load` / Addressables 预取及 `TableModel.RegisterDataPack`。待测：原文/转义重名、拼接根、BOM 位置和字符串 U+FEFF、非法转义/控制字符/深度、UTF-8/16/32 两端序与截断，精确整数和超长指数，数字不会通过字符串列，JSON null/缺表/空数组、旧表隔离与后续表提交，以及实产物换源和 Addressables 释放路径。源码完成，未在编码会话验证。

**B1.1-R1**：验证会话首次导入报告 `DataPackInput.cs.meta` 的 GUID 无效，Unity 忽略资产并报 `CS0246`／`CS0103`。已将新 meta GUID 更正为 32 位十六进制；仅元数据改变，不改文本读取及绑定逻辑。已要求隔离快照更新后复验。

## M1.2：注册重入与延迟关闭

- `TableModel.cs`：`RegisterDataPack(entry, source)` 明确入口标记、保护作用域和包受理三个状态。入口第一次调用在获取宿主状态前建立标记；任何受护回调的重入优先返回 `RegistrationInProgress`。自定义 `ProtectExecution()` 返回后复查 `IsClosing`／Model／宿主状态；不再接收工作时由 `RejectNotReady()` 返回 `NotInitialized`，未读声明、未改变 ID 或优先级。宿主状态/协调器检查、作用域构造或退出异常按原边界传播。
- `GetDefaultLifecycleOwner(owner)` 仍依据接口实现映射选择 Core 默认保护或旧协调接口。`RegisterInDefaultScope(entry, source)` 在 `RunExtensionExecution` 的回调内结束登记标记；自定义宿主则外层 `finally` 先清标记再 `Dispose`。二者结算关闭时重新调用登记应看到未就绪而非重入。无协调器宿主继续自行管理关闭。
- `RegisterDataPackCore(entry, source)` 只负责声明快照、受理以及逐表调用 `RegisterTable`。声明异常归 `InvalidEntry`；受理前无状态变更，受理后不回退 ID/优先级。加载／解码内排队关闭不会切断已受理的包，退出作用域后再清理。

### 交接 B1.2

公开入口 `TableModel.RegisterDataPack`。待测：重入分别触发于状态/`IsClosing`/`ProtectExecution`、保护成功后转关闭不读声明、入口及作用域异常后可重试、拒绝不占 ID/优先级、关闭清理重入诊断、声明/加载/解码内关停顺序和三类宿主对照。源码完成，未在编码会话验证。

## M2：生成期行键预检

- `Tools/ConfigDataPacks/config_data_packs.py`：`is_pack_id(name)` 与 `validate_packs(packs)` 共用 ASCII 来源规则；后者仍拒绝重复、不在 Int32 内或乱序的优先级，允许同级并保持声明顺序。`get_row_owner(key)` 返回有效键的来源字符串，非法返回 `None`；本地键用 Unicode 类别排除控制/空白/大写/标题式字母，排除第二个冒号，不修剪或归一化。Python 和 Unity 的 Unicode 数据表版本各由宿主决定，本切片不引入额外分类依赖。
- `read_export(folder, name)` 读取真实导出 UTF-8 JSON 文本并返回路径／文本；`keys` 仍为独立 `diff` 提供键集合，不验证整批覆盖关系。
- `preflight_rows(packs, schemas, folders)` 按声明及每包表名顺序检查 JSON 数组、行 ID 和同表合并边界。输入为已比较结构的临时导出；局部状态包括已知来源、每表已验收键和当前输入的去重集合。已废除键不从集合删除。错误抛 `BuildError`；行错误含包、表、导出路径、一基行序及键。成功输出为 `(pack_id, table_name)` 到本次导出文本的映射，不重新序列化数据。
- `collect(project, config_root, work, include_overlays)` 在 Schema 检查之后、读取 C# 或制定资产输出计划之前调用预检。`sync(project, config_root, output_root, check, fixture)` 共用该入口；`--check` 明确不调用 `publish`，`fixture=True` 也不绕过预检；模板 `init` 仍只复制，随后的 `generate` 执行规则。读写所有权、分阶段发布及恢复策略不变。

### 交接 B2

公开入口：Python CLI `generate` / `generate --check`，同产物链的 `sync(..., fixture=True)`；可在单测直接调用 `is_pack_id`、`get_row_owner` 和 `preflight_rows`，不构成新的对外 CLI。待测：中立矩阵、真实 Excel 的大小写/未知空间/外来源缺目标、别表与未来包不放行、同级/重复/废除恢复、既有输出字节不变、合法模板可重现及既有发布恢复。源码完成，未在编码会话验证。

## M3：旧视图与查询诊断

- `TableModel.OnDeinit()` 先调用各存储的 `DetachRows()`，再清理 Model 的表索引、来源、优先级和诊断。`TableStorage<TRow>` 将字典引用设为 CLR `null` 并清零有效计数；保留借出的视图对象，但不再保留大字典的容量与行引用。`TotalCount` / `TryGet` / `IsVoid` / `CopyRowsTo` 识别关闭态，`Contains` / `Get` 沿用 `TryGet`；复制仍先清空调用方缓冲，空参数仍抛 `ArgumentNullException`。新定义由原来 `CreateStorage` 建新视图，不复活旧视图。未按推测重置 Model 自身的小容器或更换行存储结构。
- `DataPackDiagnostic` 增加可选只读 `RequestedRowType`、`ActualRowType`，内部构造器默认空；`WrongRowType` 同时输出两类 `Type` 与对应文本，其余诊断类型字段仍空。`TableModel.FindTable<TRow>` 仅失配时取首个成功绑定的实际类型；`TryGetTable<TRow>` / `TryResolveReference<TRow>` 经去重后才调用 `AddQueryDiagnostic`。引用去重元组新增 `typeof(TRow)`，保留原失败类型、来源表/行键/列及目标表/键；`CopyDiagnosticsTo` 不改。
- `TableModel` 构造注释明确默认源为借用；`RegisterTable` 注释明确在已受理包中执行源回调、单表验证完才发布，业务会话是否就绪仍由调用方决定。关闭不 `Dispose` Memory 或 Addressables 输入。

### 交接 B3

公开入口：`ITableReader<TRow>`、`TableModel.TryGetTable` / `TryResolveReference` / `CopyDiagnosticsTo`、`DataPackDiagnostic.RequestedRowType` / `ActualRowType`。待测：十万行旧视图结构已失去字典引用、关闭及重建后只旧视图为空、成功查询无诊断、同类型去重／不同请求类型各记录、输入注册诊断字段保持空。源码完成，未在编码会话验证。

## M4：候选包说明与发布校验

- `Assets/NexusFramework.Config/package.json`：工作区版号保留 `0.1.0-pre.1`（见 B4-R2），`0.1.0-pre.2` 只作为后续未发布版本计划。Core `2.2.0`、Luban `1.2.0`、最低 Unity `2022.3` 和 Addressables 条件程序集未改。没有引入 Core 内部依赖变更，也未创建提交、标签或发布。
- 包内 `README.md` / `CHANGELOG.md`（含 Unity `.meta`）及 `docs/guides/G001-install-and-release.md` / `G008-config-data-packs.md`：区分候选工作区、历史已发布 Git URL 与历史本地证明；记录必装组合、可选程序集、严格输入与生成迁移、输入所有权及联合验证门槛。不将 `file:`、历史 Editor 或历史 Player 结果当候选通过。
- `Assets/Editor/NexusFrameworkValidation/PackageValidator.cs`：`ValidateAsmdefs(package, packages, errors)` 原先只从 Assets 识别包拥有的程序集。添加窄映射 `Luban.Runtime` → `com.code-philosophy.luban`，仅在 Assets 无同名时识别第三方归属，仍由 `ParseDependencies(package.Json)` 要求引用方直接声明该包，否则追加原有的「未声明」错误。不会为其他未知引用、非 Nexus 的 Assets 源码或 GUID 引用放行；映射解决文本门禁识别，不证明实际 Git 解析、安装或编译。

### 交接 B4

公开入口：`PackageValidator.ValidateAll()` / `Tools > NexusFramework > Validate Packages`；包内资料和 G001/G008。待测：声明 Luban 时接受该程序集，移除依赖仍报错，非目标校验保留；候选资料与清单一致。全仓校验仍可能报告其他包原有的文档缺失和可选引用，需按实际诊断独立记录，未在 P006 顺带调整其他包。干净 Git 候选、Unity 联验、Player 性能、以及最终签收由验证会话按实际证据列账。本编码会话未执行任何验证、构建或测试命令。

**B4-R1**：包内 `README.md.meta` 的 GUID 同步更正为 32 位十六进制；`CHANGELOG.md.meta` 格式本来正确，保持不变。已和 B1.1-R1 一起交接 Unity 导入复验。

**B4-R2（清单版本修正）**：验证会话在首轮清单标为 `0.1.0-pre.2` 时报告清单工具套件 7/10。`generate-upm-manifest.py` 已对每条传递依赖作精确比较；它不内置 Config Git 标签或版本，因此拒绝把工作区 `pre.2` 配给要求 `pre.1` 的 All 清单／Inventory 夹具是预期行为。按发布范围裁定，`package.json` 恢复工作区原版号 `0.1.0-pre.1`，保留全部 P006 代码；`README.md`、`CHANGELOG.md` 和 G001/G008 明确区分同号已发布标签、在研改动、拟定未发布版本 `0.1.0-pre.2`。CHANGELOG 保留独立 `## [0.1.0-pre.1]` 条目，现有校验器的版本规则无需改动。保留 All／外部 Inventory、Git pin 与精确检查，不降低任何合装断言。待验证会话用此版号重跑原清单全套并复查包内发布校验；在研源码结果仍不得冒充同号标签结果。

