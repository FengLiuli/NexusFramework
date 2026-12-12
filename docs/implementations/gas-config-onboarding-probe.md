# IS002：GAS 表格接入首例探针

基线：`a2cbd4e8462eeab07a9e2f0b5565dd8f1774b010`。此切片仅包含独立夹具，不是官方模板，不改变 Config、GAS 或旧 Demo 加载链。

## 数据流与生命周期

- [Tools/GasConfigOnboardingProbe](../../Tools/GasConfigOnboardingProbe) 使用本体和覆盖 Excel 工作簿，以 `ID:string`、`is_void:bool` 和标量列走现有 `config_data_packs.py generate`。属性集每行一个初始属性，ASC 每行引用一个属性集，是探针范围，不是正式表形。表间引用使用带命名空间的字符串键；生成表名和 C# 模块独立于 Demo。`set_code` 和 `attribute_code` 是对接现有 GAS 属性读写的运行时编号，不用作数据包 ID。
- [测试程序集](../../Assets/Tests/GasConfigOnboarding) 同时编译生成注册代码和探针。Config 宿主先初始化，再通过 `FileDataPackSource` 与生成的 `ConfigPackRegistration` 注册并合并。探针读取选中的有效 ASC 行，用 `TableModel.TryResolveReference` 解析属性集；缺引用时复用 Config 的结构化诊断，报告源表、行键、列和目标表、键；不会静默降级为无属性角色。其余未选中的行不做全包业务验证。
- 适配只负责把合并后的行转换成 `AttrSetDef` / `AscConfigData`，并为选中角色和属性集分配固定的测试用内部句柄。GAS 宿主 `OnInit` 调用现有 `ConfigModel` 注册，随后由真实 `GASArchitecture.OnInitialized` 安装定义。测试经生产 Carrier 请求、`EndFrame` 和下一次 `TryBeginFrame` 发布，再读公开的等级和属性查询，不借用旧 Demo 加载器、不直接注入 ECS 数据。

## 同宿主直接接入的阻断

`TableModel.RegisterDataPack` 应在架构 `Initialize()` 返回后调用；现有 GAS 在同一次初始化的 `OnInitialized()` 读取 `ConfigModel` 并安装属性集，`DescribeAsc` 只从已安装的集组装角色。后置填充 `ConfigModel` 能被 ASC 的按需查找看见，但不会补装属性集。当前可行的启动顺序是「Config 已就绪并完成合并 → 验证并映射定义 → 初始化 GAS」，而不是在 GAS `OnInit` 中注册包或在 GAS 初始化后只改 `ConfigModel`。不将两宿主桥接宣称为同宿主支持、热更或新的加载链。

## 正式接入建议的最小切片

1. **空模板**：GAS 自有版本化模板只携带 schema、表头和构建清单，不带任何 Demo 或探针数据。首批 ASC、属性集与必要的属性明细使用稳定命名空间键。先验证当前标量生成器能否用独立属性明细表表示一对多；不要假定现有工具支持 Demo 的嵌套列表、浮点或跨表引用。定义明确的数值语义，不把探针的整数初始值当正式限制。
2. **Editor 创建**：通过 Unity Editor 菜单复用内置模板资源，纯 C# 复制缺失文件；目标校验、逐文件不覆盖与重复创建为最小验收。创建不依赖 Python；工具缺失不应阻断创建。
3. **校验与生成**：Editor 保持构建清单为输入，复用 Config 工具的 `generate`、`generate --check` 与 `diff`，调用失败时呈现原诊断。业务校验在合并后解析有效键，拦截缺失、废除、重复映射或非法代码；生成的行与注册胶水不手改。首例无需旧 NF.GAS Loader 生成器；仅继续走旧 Demo 链时，沿用其现有独立步骤。
4. **可选运行时程序集**：新增可选 GAS–Config 适配程序集，依赖 Config、GAS；GAS 核心不反向引用 Config。生成的注册入口与具体行类型编译在项目宿主或项目适配程序集，由它转入适配契约；独立包不可硬引用某业务生成命名空间。首切片采用两阶段启动与确定性的字符串键到 GAS 内部编号映射，保留纯 C# 路径；若正式要求同宿主，再单独设计显式的 GAS 安装时点或入口，并验收其一次性语义。Tag、技能、效果、时间轴、Cue 和 MMC 不在首切片。
