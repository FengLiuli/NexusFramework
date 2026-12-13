# G004 从 Luban 表格生成并使用 GAS 配置

## 内容清单

最后编辑版本：未发布

适用性：本文以[仓库工具版本戳](../../Tools/LUBAN_VERSION.txt)和当前开发工作区为准。已发布 `gas-v2.1.0` 的宿主，请从 [G006 发布版接入](G006-released-packages.md#released-gas)转入[该标签的工作流](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/docs/guides/G004-luban-workflow.md)，不要复制现行 GAS 帧 API。Core 或通用 NF.ECS 不要求这套工具；程序注册配置的战斗项目也可以直接用 [G003](G003-gas-quickstart.md)。

| 内容 | 状态 | 依据 |
|---|---|---|
| [客户端表校验与导出](#导出与接入检查) | 已完成 | 未发布工作区、2026-12-08、Windows / .NET 8.0.27；`validate` 返回 `ok: true`、`validated: true`，实际在隔离目录生成 90 个 C# 文件与 10 个 JSON 表。 |
| [Unity 桥接与运行时装配](#生成-unity-桥接) | 正在进行 | [T008](../tests/T008-developer-guides.md)编译了宿主代码并验证参数映射分项；未重新生成桥接并跑通真实表到 ASC。 |

## 先分清三份产物

| 产物 | 谁生成、谁消费 | 推荐放置 |
|---|---|---|
| `cfg.*`（含 `cfg.Tables`） | Luban CLI 由 schema 生成；编译进宿主 C# | 宿主的独立生成目录，放在引用 `Luban.Runtime` 的运行时程序集下。 |
| 每表一个 `.json` | Luban CLI 由源数据生成；由宿主的资源加载机制读取 | 可先放在独立预览目录；游戏采用 `TextAsset`、资源包或宿主自己的读取逻辑。 |
| `LubanConfigLoader.cs` | GAS Editor 生成；把强类型 `cfg.*` 转成 `ConfigModel` 使用的配置 | 宿主的运行时目录，不放 `Editor/`，不覆盖手写代码。 |

安装方式见 [G001 本地开发包](G001-install-and-release.md#本地开发包)。Luban CLI / Agent 需要 .NET 8 runtime；重建工具才需 SDK。仓库提供工具二进制，[Tools 说明](../../Tools/README.md)列出 CLI、MCP、版本核对及重建方式。UPM 子包不带工具、表格或生成产物。Unity 内请另外安装 [manifest 中的 Luban Runtime](../../Packages/manifest.json)，使用自定义 asmdef 时参照 [Demo.asmdef](../../Assets/Demo/Demo.asmdef)引用 `Luban.Runtime` 和实际使用的 NF 程序集；需要可复现安装时固定宿主验证过的 Luban Runtime 提交和锁文件。

## 校验表并定位字段

1. 使用仓库 [Demo 表工程](../../Assets/Demo/Table/luban.conf)做首次导出，或以其 schema 为基础建立自己的工程。配置的 `dataDir` 为 `Datas/`，表、bean、enum 定义由 `__tables__.xlsx`、`__beans__.xlsx`、`__enums__.xlsx` 及 `Defines/` 汇总；改 schema 时也检查该表是否导出到目标组。`client` 对应 `c`，`server` 对应 `s`，`all` 汇总 `c/s/e`。
2. 改数据前先核对引用：ASC 行引用属性集、初始 Tag 和初始 Ability；属性集定义属性初值和上下限；Ability 行与时间轴任务可引用效果、Cue 和参数；效果可引用属性键、MMC 或授予的 Ability。`Tbunit` 是宿主自己的单位数据，不由 GAS 桥接统一注册。现有 GAS 表使用数值 Code；这些是表内业务键，不是 Carrier 实例 ID，也不是通用 Core/ECS 的类型键或 Tag 字符串。
3. 在仓库根执行下列命令。通过时进程返回 `0`，JSON 含 `ok: true`、`result.validated: true`。失败先读 `errors`，修表/目标组后重新校验，不覆盖上一轮生成产物。

```bash
# 从仓库根校验 Demo 表工程的 client 目标；只检查数据与引用，不写生成文件。
dotnet Tools/Luban.Agent/Luban.Agent.dll validate --conf Assets/Demo/Table/luban.conf -t client
```

| 要查询什么 | 保留同样的 `--conf` 与 `-t`，替换命令 |
|---|---|
| 本目标有哪些表 | `list-tables` |
| 表、bean 或枚举的字段及类型 | `describe --name exgas.Tbasc`（换成实际类型名） |
| 查看编译后的 schema | `schema`；可加 `--name` 过滤。 |
| 确认本机工具支持哪些命令 | `capabilities`（无需表工程参数）。 |

MCP 是可选入口；`list_tables`、`get_schema`、`describe`、`validate` 与 CLI 用于同样的排查，`generate` 使用主生成器参数。更换工作区后须更新指向 DLL 的绝对路径；`search_docs` 需要另行提供 Luban 文档根目录。**表校验通过只说明数据通过 Luban 的 schema/引用检查，不说明同名 C# 运行逻辑已经实现。**

## 导出与接入检查

不要直接用导出器写入混有手写脚本的目录；生成器会同步产物，而不是只追加文件。以下示例从仓库根用 Windows Git Bash 执行：先把 `NF_LUBAN_OUTPUT` 设置为 Unity 项目以外、新建的专用输出目录的绝对路径，再生成代码和 JSON。`$(pwd -W)` 获得 Windows 路径；其他环境改用本机的绝对表路径。这里的本地化参数复用 Demo 的 `l10n.json`，把 key 转换成 `zh` 字段值；自有表不启用时去掉 `l10n.*` 参数，不依赖该转换实现运行时语言切换。

```bash
# 从同一次 client 导出取得配套的 C# 表类和 JSON；输出目录须预先设为专用目录。
# `:?` 在 NF_LUBAN_OUTPUT 缺失或为空时立即停止；最后几项仅为 Demo 导出指定中文列，不负责运行时切换语言。
dotnet Tools/Luban/Luban.dll -t client -c cs-simple-json -d json \
  --conf Assets/Demo/Table/luban.conf \
  -x "outputCodeDir=${NF_LUBAN_OUTPUT:?Set a dedicated output directory}/code" \
  -x "outputDataDir=${NF_LUBAN_OUTPUT}/json" \
  -x l10n.provider=default \
  -x "l10n.textFile.path=*@$(pwd -W)/Assets/Demo/Table/Datas/l10n.json" \
  -x l10n.textFile.keyFieldName=key \
  -x l10n.textFile.languageFieldName=zh \
  -x l10n.convertTextKeyToValue=1
```

预期 `code/Tables.cs` 与 `json/exgas_tbasc.json`、`json/exgas_tbability.json` 等同时存在。检查目标组、JSON 文件名和行数据，再将**同一轮**产物导入宿主。不替换工程中另一套同名 `cfg.*` 或为生成文件另起第二份程序集；若项目确实有多套表，先解决顶层模块与桥接方案，不复制默认生成器当作通用多 schema 适配器。

**隔离导出优先用上述 CLI。** Windows [gen.bat](../../Assets/Demo/Table/gen.bat) 已移除 `pause`，默认写[已提交的 Demo JSON 目录](../../Assets/Demo/DataGenerated/Luban/Json/GAS)和 `Assets/Demo/Emberheart/GAS/TableClass`。要隔离两类产物，必须同时传入 JSON、C# 两个专用输出目录；只传第一个仍会写入工程表类。仅在退出码为 0 时继续生成桥接。[GASSetting.asset](../../Assets/Settings/GASSetting.asset) 与 Demo 默认路径一致；`NF.GAS > 导出 Luban JSON 表` 在后台等待，看到退出码 0 并完成表类编译后再生成桥接，旧项目请核对自定义路径，见 [IS003](../issues/IS003-luban.md#导出路径与编辑器等待)。

## 生成 Unity 桥接

1. 等刚导入的 `cfg.*` 编译成功。在 `NF.GAS > Settings` 设置 **LubanConfigLoader 输出路径**指向宿主专用文件，例如 `Assets/Game/Generated/LubanConfigLoader.cs`。若使用 Editor 磁盘加载，再让传入的 JSON 路径指向本轮实际输出；设置不会自动分发 JSON 给 Player。
2. 运行 **NF.GAS > Generate > LubanConfigLoader**，等 Unity 重新编译。应产生一个 `NexusFramework.GAS.Config.LubanConfigLoader`。保留一份生成文件，不手改；表结构、参数 bean 或 GAS 版本变化后，重复“导出 → 编译表类 → 生成桥接 → 重新编译”。查生成逻辑见 [LubanConfigLoaderGenerator](../../Assets/NexusFramework.GAS/Editor/CodeGen/LubanConfigLoaderGenerator.cs)，查产物形状见 [仓库生成文件](../../Assets/Demo/Emberheart/GAS/Generated/LubanConfigLoader.cs)。
3. 每个表里的多态 `cfg.*` bean 是配置数据，不是 GAS 的 AbilityLogic、MMC、Cue 或 Task 实现。先根据 [G003](G003-gas-quickstart.md)落实运行时扩展和注册，再检查转换出了预期的配置类型及参数。遇到名称歧义时区分 `cfg.*`、`NexusFramework.GAS.Config` 和 `NexusFramework.GAS.ECS`。

## 给项目增加一个多态参数

以表里的 `ALApplyEffect` 为例：生成器按 `row.AbilityLogic.GetType().Name` 查找 **短名** `ALApplyEffect`。纯 C# 示例用的 `Type.FullName` 可以保留，但只注册全名不足以服务现行表格。给 `TableBattle` 增加引用 `NexusFramework.GAS.ECS`，并在下文 `OnInitialized()` 的 `LoadTables` 之前注册本次用到的实现和参数：

```csharp
// 生成器使用表侧类型的短名；只登记完整类型名会让这条表记录无法找到映射。
var key = nameof(ALApplyEffect);
AbilityLogicFactory.Register(key, typeof(ALApplyEffect));
// 实现与参数是两项注册：前者负责执行，后者让桥接能实例化运行时参数。
AbilityLogicFactory.RegisterAbilityLogicParam(key, typeof(XParamEffectIDs));
```

- 自定义 Logic / Task 时，先实现 GAS 类型和它的 `XParam`，再在 Luban 的对应多态 bean 下定义子型及字段。Logic 和 Task 分别登记实现、参数类型；Catcher、Cue、MMC 使用各自的注册表。表输出的短名不能依赖命名空间区分，避免不同模块声明同名 bean。用不到的类型不必注册，但实际出现在待交付表中的类型必须有实现。
- 运行时 `XParam` 要能通过公开无参构造创建。普通成员用 `BeanField` 指定源字段、顺序和 setter；多态成员用 `BeanPolymorphicField` 由已注册类型解析子参数。对照 [XParamFiller](../../Assets/NexusFramework.GAS/Config/XParamFiller.cs)；例如读取 `LayerMask` 配置时也可以让 setter 接受 `int`。不要只看字段名像不像，需用填充后实例断言数值、数组和子参数类型。
- **注意 `Param` 包装层。** 仓库生成的 `cfg.ALApplyEffect` 把 `IDs` 放在 `row.Param.IDs`，当前桥接的 `CreateAbilityLogicParam` 却把整个 `row` 传给 `XParamFiller.Fill`，不会自动解开这层。自有 schema 要与生成器传入的结构一致；对已有的嵌套结构，可在宿主手写转换或改用代码注册。不要手改生成文件或把默认参数当作读表成功。详见[已知问题](../issues/IS003-luban.md#nested-ability-param)。

  在宿主自有的转换方法中（`row` 是 `cfg.ALApplyEffect`），显式映射并检查，再将 `mapped` 赋给 `MCConfAbilityLogic.Param`：

  ```csharp
  // 创建 GAS 的运行时参数对象，不直接把 cfg 类型交给技能逻辑。
  var mapped = new XParamEffectIDs();
  // 把内层 Param 传给填充器；IDs 位于这一层。缺字段或空数组应在启动时暴露。
  if (!XParamFiller.Fill(mapped, row.Param) || mapped.IDs.Length == 0)
      throw new System.InvalidOperationException("Ability effect IDs are missing.");
  ```
- 每次变更后复验「Luban 源字段 → `cfg` 生成字段 → C# 注册键 → 实际 `XParam` → 技能执行」。生成器的 `ValidateConfigs()` 可在 `LoadTables` 后检查逻辑参数注册和部分引用；它不是全表的运行时验证。该方法在未加载时也可能返回空列表，先确认 `Tables` 非空，再检查输出及转换日志。

## 在宿主装配并验收

在同一架构实例的 `OnInitialized()` 中加载并向模型注册，再调用 `base.OnInitialized()` 安装生产战斗运行时及 Tag Code 映射。下面的 `readJson` 由宿主提供，接收表名（不含 `.json`），返回已经可读的 JSON 字符串。先通过宿主资源系统准备这些文本，再构造并 `Initialize()`；不要在初始化钩子中等待异步资源。

```csharp
using System;
using Luban.SimpleJSON;
using NexusFramework.GAS;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.Models;

public sealed class TableBattle : GASArchitecture
{
    // 资源如何读取由宿主决定；回调接收不带扩展名的表名并返回已可用的文本。
    private readonly Func<string, string> readJson;

    public TableBattle(Func<string, string> readJson) => this.readJson = readJson;

    // 用已生成的桥接替换默认 JSON 加载器，不是把同一加载器注册两次。
    protected override IConfigLoader CreateConfigLoader() => new LubanConfigLoader();

    protected override void OnInitialized()
    {
        // 此时组件已初始化；在此处加载前完成本项目的 Logic、Task、Catcher 等类型注册。
        var loader = (LubanConfigLoader)GetUtility<IConfigLoader>();
        // 先把同批 JSON 解析成强类型表，再将表数据转换并登记到当前架构的模型。
        loader.LoadTables(name => JSON.Parse(readJson(name)));
        loader.RegisterAllConfigTo(GetModel<ConfigModel>());
        // 最后交给 GAS 安装战斗运行时与 Tag Code 映射，确保它使用刚登记的配置。
        base.OnInitialized();
    }
}
```

- 示例采用直接构造。若改用架构工厂，需提供其要求的公开 `(byte instanceId)` 构造器，另由宿主在初始化前准备可访问的数据装载入口。仅在 Editor 中从磁盘读 JSON 时也可用 `LoadTablesForEditor(jsonDir)`；不要在 Player 脚本无条件调用它。
- `LoadTables` 在同一实例有表后不会重新装载；`RegisterAllConfigTo` 才写入 `ConfigModel`。字典条目会按键覆盖，但 Cue/MMC 数组和 Tag 层级是整体替换，不能把多次注册当作任意多源合并或运行时热更新机制。为例行生成使用单一合并输出，切换配置后重建架构再验收。不要把 `LoadRaw` / `ParseAbility` 当作生成桥接入口；两种 loader 的接口形态相同，行为不同。
- 验收时选一条自有、配齐运行逻辑的 ASC 行：先用 `ConfigModel.GetAscConfig` 确认存在，再按 [G003](G003-gas-quickstart.md)开帧、`RequestCreateGASCarrier`、封口并在下一次开帧检查创建回执、等级、属性、Tag 和初始 Ability。然后提交至少一次实际 Ability/Effect，检查状态或数值变化。**角色创建成功不能替代配置校验**：当前缺失的 ASC ID 会回退到空的等级 1 角色，缺失的属性集或能力配置还可能被跳过。

| 现象 | 定位方法 |
|---|---|
| 找不到 `cfg.Tables` / `Luban.SimpleJSON` | 检查导出目标、表类命名空间、asmdef 引用和编译错误；先修表类再生成桥接。 |
| 初始化报缺表或无法反序列化 | 核对实际文件名、目录、资源导入方式，以及 C# 和 JSON 是否同目标同批生成。 |
| 数值、初始能力或 Tag 缺失 | 对照 ASC 实际引用；确认注册发生在 `base.OnInitialized()` 前，按发布时点查询。 |
| 生成成功但技能不执行 | 检查 `cfg` 多态类型的运行时同名实现、参数映射、许可条件与请求回执。仓库 JSON 中的 `ALMoveTo` 等不能直接当作真实战斗验收配置；仓库 Demo 主路径使用程序注册。 |

更多边界见[已知问题](../issues/IS003-luban.md)，不要把这套 GAS 桥接理解为自动注册通用 ECS 属性集、可热加载数据包或存档格式。
