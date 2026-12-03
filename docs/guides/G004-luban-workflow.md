# G004 Luban 表校验、导出与 GAS 桥接

## 内容清单

最后编辑版本：未发布

适用性：[Luban 版本戳](../../Tools/LUBAN_VERSION.txt)记录的 v5.1.0 与 GAS `2.0.0`；已有客户端表校验证据，本次文档重构未重跑完整生成链。

| 内容 | 状态 | 依据 |
|---|---|---|
| 客户端表校验步骤 | 已完成 | `43649f9` 上的历史运行，Agent 返回 validated: true。 |
| 重新导出和桥接 | 正在进行 | 静态核对步骤，未复跑完整生成链。 |
| 真实表到 ASC 验收 | 未开始 | 尚无具有配套逻辑并跑通的验收样例。 |

## 先校验表

从仓库根目录操作，安装 .NET 8 runtime；重建工具才需要 SDK。示例配置是 [luban.conf](../../Assets/Demo/Table/luban.conf)，源表位于其相邻 `Datas/`。

```bash
dotnet Tools/Luban.Agent/Luban.Agent.dll validate --conf Assets/Demo/Table/luban.conf -t client
```

预期退出码 `0` 且 JSON 含 `ok: true`、`validated: true`。失败按 `errors` 中的表或字段定位，不继续覆盖输出。查表时将 `validate` 改为 `list-tables`；查单表可用 `describe --name exgas.Tbasc` 并保留相同 `--conf`/`-t`。MCP 为可选入口，重建与本机路径配置见[工具说明](../../Tools/README.md)。

## 导出与接入检查

1. 先明确三个不同的目录：仓库已提交的 Demo JSON 在 [`Assets/Demo/DataGenerated/Luban/Json/GAS`](../../Assets/Demo/DataGenerated/Luban/Json/GAS)，[脚本](../../Assets/Demo/Table/gen.bat)默认写 `Assets/Demo/TableData`，[编辑器设置](../../Assets/Settings/GASSetting.asset)则指向 `Assets/DataGenerated/Luban/Json/GAS`，且表工程路径仍是占位值。若使用 Editor 读取或配置面板，先让使用端指向本次实际输出。
2. 自动化直接调用 CLI，不运行末尾带 `pause` 的 `gen.bat`。先在专用空输出目录预览，避免导出器清理包含手写文件的目录。下面的 Git Bash 命令假设在仓库根并且 `NF_LUBAN_OUTPUT` 已设为新建专用目录的绝对路径；把输出放在 Unity 项目之外可避免自动导入。

```bash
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

3. 在宿主先安装 `com.code-philosophy.luban`，让承载生成代码的 asmdef 引用 `Luban.Runtime`（参照仓库的 [manifest](../../Packages/manifest.json) 和 [Demo.asmdef](../../Assets/Demo/Demo.asmdef)）。核对表类与 JSON 后再应用到宿主；等 `cfg.*` 编译完成，运行 `NF.GAS > Generate > LubanConfigLoader`，确认新一轮编译无误。不要手改生成文件。
4. 在宿主重写 `GASArchitecture.OnInitialized()`：组件已经初始化，此时用同一 `LubanConfigLoader` 实例加载表（`LoadTables` 或 Editor 的 `LoadTablesForEditor`），调用 `RegisterAllConfigTo(GetModel<ConfigModel>())`，最后调用 `base.OnInitialized()` 烘焙 Tag。不要在 `OnInit()` 当中提前做需要 Ability、Cue 或 MMC 类型映射的转换；确认表引用的类型已注册，尤其是宿主程序集扫描之外的扩展。
5. 初始化完成后创建带 ASC 配置的载体，检查等级、标签、属性和初始能力，再实际激活能力断言效果。仓库的示例 JSON 含 `ALMoveTo` 等只有表数据定义、缺少对应运行时逻辑的类型，不能直接当作端到端验收样例。

[设计与边界](../designs/D012-luban-integration.md) · [验证证据与未测范围](../tests/T005-project-verification.md#luban-checks)
