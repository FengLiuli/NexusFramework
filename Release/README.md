# NexusFramework 3.0.0-pre.1

此版为 Unity 2022.3 预发布组合。每个 NF 组件的 UPM 目录都带一份 `Documentation~/Atlas/<组件>.atlas.json`。只使用运行时无需安装 NexusAtlas。

## 选择 UPM 依赖

将下表所选文件中 `dependencies` 的条目合入游戏工程的 `Packages/manifest.json`，保留已有无关依赖。Git 子目录的地址需要逐项声明。先保存清单和锁文件，检查同名本地包或嵌入包。Unity 解析后，核对 `Packages/packages-lock.json` 的 Git 修订和缓存中的 `package.json`。同一组合的十个标签指向同一个交付提交。

| 目标 | UPM 片段 | 入口 |
| --- | --- | --- |
| 在场景里创建会话 | [Core](upm/core.json) | Architecture |
| 读取帧快照 | [ECS](upm/ecs.json) | ECSRuntimeService |
| 第一次施法 | [GAS](upm/gas.json) | GASArchitecture |
| 从配置表读图鉴 | [Config](upm/config.json) | TableModel |
| 加载图标 | [Asset](upm/asset.json) | AssetService |
| 查询译文 | [Localization](upm/localization.json) | LocalizationCatalog |
| 回收粒子与声音 | [Presentation](upm/presentation.json) | PresentationView |
| 按包启停 | [Content](upm/content.json) | LocalContentHost |
| 独立使用一瓶药水 | [Inventory](upm/inventory.json) | Use |
| 战斗确认后扣库存 | [Inventory + GAS](upm/inventory-gas.json) | ReserveUse、ResolveUse |
| 使用战斗表 | [GAS + Config](upm/gas-config.json) | GasTableConfiguration |
| 使用内容包和配置 | [Content + Config](upm/content-config.json) | 三包药水样例 |
| 从宽表加载译文 | [Localization + Config](upm/localization-config.json) | WideTableAdapter |
| 完整组合 | [All](upm/all.json) | 九个模块与 All 的固定版本 |

[版本、标签和知识摘要](manifest.json)中 `revision` 表示打包知识前的完整源码提交。交付标签另含知识包和发行文件。Config 依赖固定修订的 Luban。GAS 战斗执行层已从 ECS 移入 `NexusFramework.GAS.Execution`。独立 Localization 替代旧 Content 内的同名程序集，升级请先看 [All 迁移步骤](../Assets/NexusFramework.All/README.md#从旧版升级)。

## 在游戏工程使用知识

NexusAtlas P074 v2 负责安装和更新。用 `atlas status` 核对当前游戏工程。首次建立独立库时使用 `atlas init`。运行 `atlas package scan Library/PackageCache`，按已解析组件核对各文件与该版 [manifest.json](manifest.json) 所列的摘要和版本。使用嵌入包时扫描 `Packages`。扫描只列出候选。

[Atlas 计划](atlas)与 UPM 片段同名。保留 NF 源码检出目录时可以直接预览对应计划。只使用 UPM 缓存时，将所选计划复制到游戏工程，在该副本中把各项 `file` 指向扫描得到的实际路径，保留发布的摘要和 `install`。无需访问 NF 开发库。以下以游戏工程根目录下调整过路径的 `inventory.json` 为例。

```powershell
$p = atlas package preview ./inventory.json | ConvertFrom-Json
if (-not $p.ok) { throw ($p.issues | ConvertTo-Json) }
$r = $p.data.effects | Where-Object kind -eq 'package.install'
$r | ConvertTo-Json -Depth 12
```

确认来源、版本、变更、缺项和本地编辑处理后再提交。知识为精简版，原页保留公开用法之间的引用。精简标志表示省略了部分内部记录或范围外的可选链接。测试用例供核对预期行为。

```powershell
if (-not $r -or $r.pending.Count) { throw '请先核对预览并处理未决项' }
atlas package commit $p.data.preview $p.data.digest $p.data.opId
atlas package status
atlas discover "一瓶药水"
```

用 `atlas get ID` 核对结果。完整问句可能没有命中，可按“一瓶药水”或 `ReserveUse` 检索。增加 GAS 后用对应组合计划重新预览。升级时选择新版计划和文件，处理冲突后再提交。回退先恢复配套的 Unity 清单和锁文件，再从 `atlas package status` 的历史选择本库序号，用包含 `rollback` 的计划预览并确认。

## 维护者发布检查

1. 确认版本号和依赖，更新变更记录，提交干净的源码版本。按实际使用检查 NF 工程库的选区、修订及所有精简位置。审查报告仅留在发布方。
2. 在绑定的 NF 工程使用 `node Tools/Atlas/export-release.mjs REPORT CHECKOUT SOURCE_COMMIT NEW_DIR` 通过 NexusAtlas 原生预检、导出。REPORT 为内部审查通过的用法选区报告，CHECKOUT 为候选源码根目录。使用 Node 24 和指向 P074 构建的 `NEXUSATLAS_ROOT`。
3. 在候选根目录运行 `python -I Tools/release-upm.py --stage NEW_DIR`，复查并提交十个原生文件与 Release 清单。运行 `python -I Tools/release-upm.py`。程序核对源码、Git 跟踪、版本、摘要、声明依赖、页面归属与引用，并重建预期的两组清单检查差异。
4. 从交付提交在干净工程验证。为各组件建立对应的带注释标签，运行 `python -I Tools/release-upm.py --tags`，通过后原子推送分支与标签。不要覆盖旧标签。
