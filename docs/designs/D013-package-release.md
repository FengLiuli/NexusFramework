# D013 UPM 包与发布设计

## 内容清单

最后编辑版本：2.1.2

现行版本：Core `2.1.1`、GAS `2.1.0`。两包使用各自标签；工作区验证与 Git 标签安装分开记录。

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
