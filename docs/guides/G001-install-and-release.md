# G001 UPM 安装与发布维护

## 内容清单

最后编辑版本：2.1.1

适用性：Core 单装 `2.1.1`；GAS `2.1.0` 仍配套 Core `2.1.0`。从 `2.0.0` 升级请先查阅 [`2.1.0` 迁移表](../implementations/I002-core-service-composition.md#api-迁移与-core-示例)。

| 内容 | 状态 | 依据 |
|---|---|---|
| Git 包安装说明 | 已完成 | 分列 Core 单装和 GAS 精确配套；执行结果见 [T005](../tests/T005-project-verification.md#core-211-verification)。 |
| 发布维护说明 | 正在进行 | 包文本、工作区测试及 Git 标签安装分别记录，未验证环境见 [T005](../tests/T005-project-verification.md#release-checks)。 |

## Install

包清单声明 Unity `2022.3.0f1`；如果要复用仓库回归环境，使用 `2022.3.62f2c1`。在宿主 `Packages/manifest.json` 的现有 `dependencies` 中合并所选组合，不替换其他项目依赖。

**只装 Core `2.1.1`：**

```json
{
  "dependencies": {
    "com.nexusframework.core": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework#core-v2.1.1"
  }
}
```

**安装 GAS `2.1.0`：** 其清单仍精确依赖 Core `2.1.0`，使用原配套标签。

```json
{
  "dependencies": {
    "com.nexusframework.core": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework#core-v2.1.0",
    "com.nexusframework.gas": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework.GAS#gas-v2.1.0"
  }
}
```

等待 UPM 解析，在 Package Manager 核对包名和版本，在 Console 确认没有依赖或编译错误，再跑 [Core 示例](G002-core-quickstart.md)或 [GAS 接入步骤](G003-gas-quickstart.md)。自有 asmdef 按需引用 `NexusFramework` 或 `NexusFramework.GAS`；Git 安装包不会带仓库的 Demo、测试或 `Tools/`。不要在已含这两套 `Assets` 源码的仓库开发工程重复装包。

## 发布维护

1. 按[包及发布设计](../designs/D013-package-release.md)确定受影响的包、版本与依赖组合，在对应包的 `package.json`、README、CHANGELOG 更新可验证的说明；若有过渡 API，使用 `Tools > NexusFramework > Regenerate Transitional API Lists` 生成区块。
2. 使用 `Tools > NexusFramework > Validate Packages` 检查文本元数据并记录结果，再按[发布检查](../tests/T005-project-verification.md#release-checks)在干净宿主验证 Core 单装、Core + GAS 安装和示例编译。两者不可互相替代。
3. 更新受影响的现行文档及对应索引；已对照的历史结果以原发布快照保留。发布获准后只为实际交付的包标记 `core-v<version>` 或 `gas-v<version>`，从相应标签复验宿主依赖。工具菜单不会创建或推送标签。

兼容性以实际验证的 Editor、包组合和目标平台为准；工作区的测试结果不证明 Git 安装、最低 Unity 版本或 IL2CPP Player 兼容。
