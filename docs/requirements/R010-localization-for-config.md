# R010 配置表本地化适配

## 内容清单

最后编辑版本：2.0.0

| 内容 | 状态 | 依据 |
|---|---|---|
| [多语言宽表及诊断](#宽表输入与注册结果) | 已完成 | 确认基准：`core-v2.0.0` [R010 需求快照][r010-old] RC1–RC14；不包含分表替换裁决或实现结果。 |
| [同来源分表覆盖](#同来源分表覆盖) | 已完成 | 以来源命名空间内的字符串表身份独立替换与撤销；同来源分表键冲突整表拒绝。 |
| [交付验收](#验收条件) | 正在进行 | 已有[独立 EditMode 夹具](../../Assets/Tests/LocalizationForConfig/WideTableAdapterTests.cs)，`Logs/is004-updated.xml` 中 WideTableAdapterTests 4/4，覆盖合并、分表拒绝、回退及覆盖率。 |

## 范围

- `NexusFramework.LocalizationForConfig` → 多语言配置表适配。
- `NexusFramework.LocalizationForConfig` → 孤儿键与覆盖率报告。

## 目标与边界

一次接受一个本地化子包的宽表输入，验证后将各语言条目交给 [R009 核心](R009-localization.md)，不另写语言选择、链排序、回退或 UI。适配器需读 [R006 Config](R006-data-pack-config.md) 的表视图才能校验目标包中是否有对应键，这正是核心不做此事的原因。数据源与加载由调用方选择；不发现宽表、不隐式发现语言、不做编辑器/翻译导入导出，不把多表本身合成一张表。现有 Demo 的私有 `l10n.json` 不代表该库已交付。

## 宽表输入与注册结果

- 单个子包输入包含来源标识、精确 `targets`、优先级、表名、表读取视图（`ITableReader<TRow>`）、显式列映射与行/键提取能力；适配器对具体生成行类型零知识。纯数据 mod 复用宿主预编译的行类型，不能添加未声明列或附带同名类型副本。
- 表使用字符串 `ID` 文本键及至少一个声明过的语言列，可含说明列。列名是合法 C# 标识符（如 `zh_cn`）；`zh_cn` 对应 `zh-CN` 来自显式映射，不靠名称猜测。适配器和核心使用同一套语言标签校验；看似语言列却未映射的列告警并忽略，说明列不注册。空单元格跳过，不应拦截语言回退。
- 表内重复键（`DuplicateKey`）、不合法的键或语言映射、键命名空间不在目标列表时拒绝整表；诊断标明表、键或列及期望值。成功后按语言注册，继承相同来源、目标、优先级；结果按表返回成功/失败、行数、各语言的有效条目数及忽略的列，拒绝一张表不得污染其他已注册表。

## 孤儿键与覆盖率

按目标分组，对照目标包已注册的表视图：译表有键但目标表没有对应键时仅告警，文本仍可注册；目标未注册则标为待校验，不认定为孤儿。一个表可涵盖多目标并按键前缀归组。按 `(子包, target, 语言)` 统计该组有效非空单元格 / 总条目数，说明列不参与。启动完成后集中输出，可结构化导出供 Editor/CI，日志仅作摘要；检测只读、报告不阻断启动，也不改变文本。

## 同来源分表覆盖

`NexusFramework.LocalizationForConfig` 随 Content 分发，不强制安装 Config。UPM 下由 Version Defines 检测 `com.nexusframework.config`（不限版本，含预发布版），以 `NF_CONFIG_AVAILABLE` 约束程序集；直接使用 Assets 源码的工程由宿主提供同名符号。

[WideTableAdapter](../../Assets/NexusFramework.Content/Integrations/LocalizationForConfig/WideTableAdapter.cs) 以 [R009 分表契约](R009-localization.md#同来源分表覆盖) 的 `tableId` 为子包身份，独立于 Config 物理表名。宿主提供除 ID、is_void 外的列描述及读取委托；适配器读取有效行，完成全部列校验后一次提交。空值保留行身份，但不构成翻译。撤销经核心 `RemoveTable` 或 `RemoveSource`，不改变 Config 原表。

`BindTarget` 绑定目标有效行视图，按完整 ID 匹配。每次返回的 `WideTableResult` 为当次快照，由调用方在启动后集中汇总；目标缺失或读取异常仅记待校验。夹具使用 `MemoryDataPackSource → TableModel.RegisterDataPack → GetTable`，重复键经选择器制造，因 Config 在读表前已拒绝原始重复 ID。

## 验收条件

### AC-R010-01 宽表注册与回退

一张表提供 `en`、`zh_cn`、`ja` 三列并显式映射；一次注册后三个语言均可经 R009 查询，`zh-CN` 能命中 `zh_cn`；另以 `ja` 全空夹具验证本次未引入空文本，查找仍走上位或默认语言。

### AC-R010-02 拒绝与忽略

给定 `targets = ["core"]`，含 `com.other:ui.ok` 的整表拒绝，诊断含表名、键和期望目标，不修改既有表或文本；重复 `ID` 与非法列映射分别有诊断。`fr` 未映射时告警、排除 `fr`，已映射列仍注册；说明列被忽略。

### AC-R010-03 孤儿与覆盖率

目标已注册但缺少 `core:ui.removed` 时，报告列出该键但不回滚注册；未注册目标标为待校验。夹具提供 900 行，其中某目标的 `zh_cn` 非空 812 行，结构化报告能读到 `812/900`（约 `90.2%`），可从目标、子包与语言定位；报表不改运行时查询结果。

### AC-R010-04 分表隔离

用同一内容包的两张宽表（同语言、含相同及不同键）检查分别提交、重载与整表拒绝后的最终结果，和 [R009 的分表验收](R009-localization.md#ac-r009-04-分表重载)共用契约。

历史依据：[R010 宽表与报告快照][r010-old]、[内容包模型](../brainstorms/B001-content-pack-model.md)。

[r010-old]: https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/requirements/R010-localization-for-config.md
