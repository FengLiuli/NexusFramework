# D013 UPM 包与发布设计

**外部 Unity 项目优先使用 [GitHub URL 安装](../guides/G001-install-and-release.md#install)**。本地路径仅供源码联调；Inventory 和 All 不在本次远程安装范围。

## 内容清单

最后编辑版本：未发布（六包与聚合安装）

## 工作区本地安装

[All](../../Assets/NexusFramework.All/package.json) 是纯依赖包 `com.nexusframework.all` `0.1.0-pre.1`，不含程序集，不复制六包源码。下表省略包名前缀 `com.nexusframework.` 和目录前缀 `Assets/`。这是本地组合，不代表六包已在注册表或同一 Git 标签可用。相同版本文本也不代表历史标签与工作区内容相同。

| 包 | 目录 | All 精确依赖 |
|---|---|---|
| `core` | `NexusFramework` | `2.2.0` |
| `ecs` | `NexusFramework.ECS` | `0.2.0-pre.2`（候选） |
| `gas` | `NexusFramework.GAS` | `2.2.1`（候选） |
| `config` | `NexusFramework.Config` | `0.1.0-pre.1` |
| `content` | `NexusFramework.Content` | `0.1.0-pre.1` |
| `inventory` | `NexusFramework.Inventory` 或显式包目录 | `0.1.0-pre.1` |

仅添加 All 的 `file:` 路径不能让 UPM 推断其余包的位置。运行 [清单生成器](../../Tools/generate-upm-manifest.py)，将输出中 `dependencies` 的键值合并进**外部消费工程**已有的 `Packages/manifest.json`，保留无关字段；若同名包已有其他来源，先核对版本和来源。不要把片段重定向到现有清单，也不要在已将源码放进 `Assets` 的本仓库重复安装。路径为当前机器的绝对 `file:` 引用，换机重新生成。

按需安装 GAS（递归带入 ECS 和 Core），或安装除库存外的五包（不含 All）：

```bash
python -I Tools/generate-upm-manifest.py gas
python -I Tools/generate-upm-manifest.py gas config content
```

**Inventory 联装前置条件**：使用包含 [`CarrierGroupIndex<TKey>.CopyTo(TKey, List<int>)`](../../Assets/NexusFramework/DataCarrier/CarrierGroupIndex.cs) 的主树 Core `2.2.0`，同时提供 Config `0.1.0-pre.1` 及其 Luban 来源。外部 Inventory 的清单也须将 Core 依赖对齐到 2.2.0；清单生成器只核对包元数据，不能替代源码编译。

完整安装时 Inventory 仍独立维护。`--inventory` 指向有 `package.json` 的包目录，不是仓库根；未提供则只查上表默认路径。缺失时 `all` 失败且不输出残缺 JSON，不猜测其他工作树，也不降级为五包。

```bash
python -I Tools/generate-upm-manifest.py all --inventory "D:/Deps/NexusFramework.Inventory"
```

脚本仅解析所选入口的递归依赖，检查包名、每条本地依赖的精确版本和循环；`com.unity.*` 仍由 UPM 解析。需要 Config 时补入 `com.code-philosophy.luban` `1.2.0` 的实际来源，默认与 [仓库清单](../../Packages/manifest.json) 一致，固定 `https://github.com/focus-creative-games/luban_unity.git#061314200e2f03307c4d90b448e1de7b85431905`；也可追加 `--luban "D:/Deps/LubanUnity"` 指向相同版本的 Unity 包，不是 Luban 生成器。脚本不下载依赖，不验证本地副本提交或修改任何宿主文件。

集中验收入口：`python -I Tools/test_generate_upm_manifest.py`。测试使用真实工作区包描述和临时 Inventory 元数据，不替代真实库存包联装。联装另查外部宿主的 `packages-lock.json` 来源及编译结果。`Assets/Editor/NexusFrameworkValidation` 自动扫描 `Assets` 一级包目录，不需要新增硬编码路径；其 README、CHANGELOG、过渡 API 和程序集检查仍是正式发布条件，不因本地清单可生成而豁免。外部 Inventory 目录不在该扫描范围内。

### 独立消费工程实测（2026-12-13）

清单生成器单测 10/10。另在 Windows Unity `2022.3.62f2c1` 下各建空工程，只复制 `ProjectVersion.txt`、写入对应生成片段和非友元 Editor 探针 `External.Consumer`。不复用主工程 Library 或锁文件。借助 `-batchmode -nographics -disableManagedDebugger -job-worker-count 2 -executeMethod Probe.Run -quit` 串行运行，单次上限 300 秒。下列为公开 API 冒烟断言，不是 NUnit 全量测试。

| 工程与输入 | 锁文件及编译 | 实际调用与结果 |
|---|---|---|
| `Content`：`content` | 仅本地 Core、Content 和内置 `jsonserialize`。生成 Core、ContentPacks、ContentPacks.Sdk、Localization，未生成 Config 或 LocalizationForConfig。 | `CopyTo` 覆盖旧值、缺组清空；`LocalPackRuntime.Start` 激活 `core`，`Stop` 成功。`PROBE PASS`，退出码 0。 |
| `AllCache`：`all --inventory <独立库存包> --luban <缓存副本>` | All、六包、Luban 的 8 个直接条目均为 `local`、深度 0，路径和依赖逐项匹配；Entities 解析为 `1.3.15`。Inventory 直接引用独立工作树包；GAS.Config、LocalizationForConfig 均生成程序集。 | 同上，另在默认实时 Core 宿主创建容器、添加 2 件物品，用 `CopyItems`、`CopyByDefinition` 核对同一堆句柄。内存数据包登记属性集、属性、ASC 和 UI 表；`GasTableConfiguration.Read` 后 `TryGetAscId` 命中，`WideTableAdapter.Register` 后 `LocalizationCatalog.Get` 返回 `Apple`。`PROBE PASS`，退出码 0。 |

本机证据根目录 `D:/NFupm-fib_sfpd`，含 `Content.log`、`AllCache.log` 及各工程 `Packages/packages-lock.json`、`Assets` 探针。Luban 为仓库 `Library/PackageCache/com.code-philosophy.luban@061314200e` 的 `1.2.0` 副本。默认 Git 片段另生成到 `AllGit`，远端 HEAD 与上文固定提交一致，但执行权限阻止该工程启动，**未验证 Unity 在线 Git 解析**。本轮不证明仅引用 All 单一路径即可安装、Inventory 能在 ECS 快照宿主运行、Player 构建或正式发布通过。

## GAS 2.2.1 补丁候选

GAS `2.2.1` 精确依赖 ECS `0.2.0-pre.2` 和 Core `2.2.0`。GAS 与 ECS 配套更新，因为技能标签、关闭清理和配置隔离涉及两包；Core、独立 Config 和 Content 不升版。All 只同步工作区的精确依赖，不随本补丁发布。`gas-v2.2.1` 与 `ecs-v0.2.0-pre.2` 是拟用标签，现有标签保持原样。此补丁收紧已接受的配置并改变生产类型注册范围，升级时按 [G001](../guides/G001-install-and-release.md#install) 迁移，而不是将两个版本的包互换。

## 历史版本记录

Core `2.1.1`、GAS `2.1.0` 两包使用各自标签；工作区验证与 Git 标签安装分开记录。

| 内容 | 状态 | 依据 |
|---|---|---|
| 包边界与版本契约 | 已完成 | Core `2.1.1` 不变更依赖；GAS `2.1.0` 仍精确依赖 Core `2.1.0`。 |
| 验证边界 | 已完成 | Core `2.1.1` 的包文本、独立 Core 和仓库验证见 [T005](../tests/T005-project-verification.md#core-211-verification)。 |

## 2.1.2 发布口径

2.1 系列继续允许以补丁号交付不兼容的底层重构；版本日志须注明迁移要求。`core-v2.1.2` 可单装，`ecs-v0.1.0-pre.1` 依赖 Core `2.1.2`，`gas-v2.1.2` 依赖同一版本 Core 与 ECS 预览。三标签对应同一提交；旧标签保持原状。安装组合见 [G001](../guides/G001-install-and-release.md#install)。

## 2.1.0 / 2.1.1 的历史范围

- NF.Core → UPM 发布
- NF.GAS → UPM 发布

## 包边界与版本契约

| 包 | 内容与依赖 |
|---|---|
| [`com.nexusframework.core`](../../Assets/NexusFramework/package.json) | 架构、消息、Carrier、Trait、Identity 与 Tag；依赖内置模块 `com.unity.modules.jsonserialize` `1.0.0`，不依赖 GAS 或 Entities。 |
| [`com.nexusframework.gas`](../../Assets/NexusFramework.GAS/package.json) | GAS 运行时和 Editor 扩展；依赖 Core `2.1.0`、Entities `1.3.15`、Mathematics `1.3.2`、Collections `2.5.7`、Burst `1.8.19`。 |

独立包允许只装 Core，也允许分别演进。两包的 `package.json` 声明 Unity `2022.3`、`unityRelease: 0f1`，而仓库编辑器版本由 [ProjectVersion.txt](../../ProjectSettings/ProjectVersion.txt) 固定；包声明并不是最低版本实测。`Assets/Demo`、仓库测试、发布校验器及外置 Luban 工具链不在两包子路径内。安装 GAS 时，Git 宿主需显式声明 Core 的 Git 依赖，否则只知道包名和版本的 UPM 无法推断同仓库子路径。

按包分别打 `core-v<version>` / `gas-v<version>`。`core-v2.1.1` 只交付 Core，`gas-v2.1.0` 和 `core-v2.1.0` 仍保留为上一批的配套标签。包以 manifest 的精确版本声明依赖；不要将未验证的更高版本直接记为兼容。过渡 API 由属性和包 README 的生成区块记录，不维护手抄清单。

## 验证边界

仓库提供 Editor 文本校验和过渡 API 扫描；它们不能替代 Git UPM 安装、依赖解析、示例编译或 Player 验证。发布流程见[安装与发布指南](../guides/G001-install-and-release.md)，验证范围见[发布检查](../tests/T005-project-verification.md#release-checks)。历史设计取舍见 [2.0.0 发布快照的 D009](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/design/D009-upm-package-versioning.md)。
