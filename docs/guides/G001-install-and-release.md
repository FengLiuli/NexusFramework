# G001 在 Unity 项目中安装、验证与升级 NF

## 内容清单

最后编辑版本：Core / GAS `2.2.0`；Config 工作区 `0.1.0-pre.1`（含未发布的 P006 改动）

适用读者：把 NF 作为依赖引入自己 Unity 项目的开发者。先确定安装组合，再使用**同一版本**的指南和源码示例。工作区包清单中的版本号可能与发布标签相同，但公共 API 不一定相同。

| 内容 | 状态 | 依据 |
|---|---|---|
| [本地 Core 单装与 Core + ECS](#本地开发包) | 已完成 | 未发布工作区；[独立宿主已验证](../tests/T007-ecs-carrier-foundation.md#切片-c-验收)。 |
| [本地生产 GAS 三包组合](#本地开发包) | 正在进行 | [仓库内生产 EditMode 已验证](../tests/T007-ecs-carrier-foundation.md#两处生产缺陷修复复测)，未验证独立三包 UPM 宿主。 |
| [固定发布标签安装与迁移](#install) | 正在进行 | 依赖组合按标签内清单核对；Core 2.1.1 的历史验收见 [T005](../tests/T005-project-verification.md#core-211-verification)，不等同于当前工作区的 Git 安装验收。 |

## 先选版本和模块

| 你的需求 | 最少安装 | 指南与运行模式 |
|---|---|---|
| 架构、消息、存档和通用实体，不依赖 Unity Entities | Core | [G002](G002-core-quickstart.md)；默认 Base 后端同步写入，写完即可读。 |
| 通用实体需要统一生产批次、逐项回执和帧快照，不需要战斗 | 配套版本的 Core + ECS | [G005](G005-ecs-snapshot.md)；宿主显式开帧、提交、封口，下一帧发布。 |
| 读取并合并独立的 Luban 配置表 | Core + Config + Luban Runtime | [G008](G008-config-data-packs.md)；不依赖 ECS、GAS 或 Content，只有选用 Addressables 来源才需另装对应 Unity 包。 |
| 用当前开发版实现战斗、技能、效果、时间轴或 Cue | 配套版本的 Core + ECS + GAS | [G003](G003-gas-quickstart.md)；`GASArchitecture` 已装配 ECS，不要再装配第二份后端或单独推进一次 ECS。 |
| 继续使用旧版 Core | `core-v2.1.1` | [G006 发布版 Core](G006-released-packages.md#released-core)；不装 ECS/GAS。 |
| 继续使用旧版 GAS | `core-v2.1.0` + `gas-v2.1.0` | [G006 发布版 GAS](G006-released-packages.md#released-gas)；由 Unity PlayerLoop 推进，不使用宿主自驱的快照流程。 |
| 要从表格生成 GAS 配置 | 所选 GAS 组合 + 宿主的 Luban Runtime 与脱离 Unity 的生成工具 | [G004](G004-luban-workflow.md)；只用 C# 注册配置时无需为此安装 Luban。 |

包清单对 Core/GAS 声明的最低 Unity 是 `2022.3.0f1`，ECS 预览清单声明 `2022.3`；要复用仓库已有验收环境，使用 **Unity `2022.3.62f2c1`**。版本声明不是所有 Editor 小版本、操作系统或 Player/IL2CPP 平台的测试结果。Git 安装还需要 Unity 能调用 Git，并能访问仓库。

## Install

### GAS 2.2.1 补丁候选（尚未发布）

补丁候选配套 Core `2.2.0`、ECS `0.2.0-pre.2` 与 GAS `2.2.1`。拟发布的 `ecs-v0.2.0-pre.2` 和 `gas-v2.2.1` 尚不能用于安装；联调请使用同一候选源码树中的 ECS 与 GAS，不要和下方标签混装。旧项目升级时，在宿主初始化阶段注册标签与属性集，并将生产类型注册迁至所属宿主的 `BattleTypes`；未知 ASC 或缺失引用会拒绝，不能沿用旧版的空角色回退。详见 [GAS 指南](G003-gas-quickstart.md)和[加固验证与限制](../tests/gas-release-verification.md)。

### 2.2.0 从 GitHub URL 安装（已发布基线）

确保 Unity 能调用 Git。单装 Core 时，在 **Window → Package Manager → + → Add package from git URL** 粘贴下面的第一个 URL（不含引号）。逐个安装时先装依赖：Core → ECS → GAS，Core 和 Luban → Config，Core → Content。

多包推荐一次编辑目标项目的 `Packages/manifest.json`。只合并需要的 `dependencies` 条目，保留其他依赖；已使用 `file:` 的同名包直接替换其值，不重复导入 Assets 源码。包内的版本号不能告诉 UPM 其他 Git 仓库或子目录的位置。

```json
{
  "dependencies": {
    "com.nexusframework.core": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework#core-v2.2.0",
    "com.nexusframework.ecs": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework.ECS#ecs-v0.2.0-pre.1",
    "com.nexusframework.gas": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework.GAS#gas-v2.2.0",
    "com.nexusframework.config": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework.Config#config-v0.1.0-pre.1",
    "com.nexusframework.content": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework.Content#content-v0.1.0-pre.1",
    "com.code-philosophy.luban": "https://github.com/focus-creative-games/luban_unity.git#061314200e2f03307c4d90b448e1de7b85431905"
  }
}
```

GAS.Config 与 Content 的 Config 适配随对应功能包提供，由各自的条件程序集在联装 Config 时启用。Addressables 不在 Config 的必装依赖中：仅需该来源时另加 `"com.unity.addressables": "1.22.3"`（程序集版本区间 `[1.22.3,2.0.0)`）。Inventory 尚未合入，本次不要通过 Git 安装 Inventory 或 All。切换版本时一起更新依赖 URL，待 Unity 完成解析后核对 `Packages/packages-lock.json` 的 Git 来源和提交，提交宿主的清单与锁文件。

上面的 Config URL 固定已发布的 `config-v0.1.0-pre.1`。P006 工作区清单虽然也声明 `0.1.0-pre.1`，但包含尚未发布的改动；`0.1.0-pre.2` 只是拟定的后续发行号，没有对应标签。工作区仍要求 Core `2.2.0` 与 Luban `1.2.0`，继续使用上面的 Luban 固定提交。试用 P006 源码前，先按 [Config 迁移说明](G008-config-data-packs.md#试用-p006-在研源码前的迁移检查) 检查真实导出和最小启动。

现行示例见 [Core](G002-core-quickstart.md)、[ECS](G005-ecs-snapshot.md)、[GAS](G003-gas-quickstart.md) 和 [Config](G008-config-data-packs.md)。旧项目见[迁移表](G006-released-packages.md#move-to-snapshots)。

### 旧版标签（仅维护既有项目）

在宿主 `Packages/manifest.json` 的现有 `dependencies` 中合并对应项（不要替换整个依赖表）。只安装已发布 Core 时可选 `core-v2.1.1`，包含读档过程中句柄复用的修复，不改变 `2.1.0` 的存档格式和公共 API：

`dependencies` 下的键是 UPM 包名；`?path=` 选择仓库中的包目录，`#core-v2.1.1` 固定独立 Core 的发布标签。只把内层依赖条目合并到已有的 `dependencies`。

```json
{
  "dependencies": {
    "com.nexusframework.core": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework#core-v2.1.1"
  }
}
```

安装已发布 GAS 时改用**下列两项**；`gas-v2.1.0` 的清单精确依赖 Core `2.1.0`，不要套用上面的 Core 单装条目。Git 子路径只指定一个包，UPM 不会从同仓库路径推断另一个 Git 依赖。

两行分别固定 Core 和 GAS，因为 Git 子路径只安装一个包。GAS 2.1.0 要求 Core 2.1.0，不要把第一行换成上面的单装版本。

```json
{
  "dependencies": {
    "com.nexusframework.core": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework#core-v2.1.0",
    "com.nexusframework.gas": "https://github.com/FengLiuli/NexusFramework.git?path=/Assets/NexusFramework.GAS#gas-v2.1.0"
  }
}
```

已发布的 `gas-v2.1.0` 直接依赖 Entities `1.3.15`、Mathematics `1.3.2`、Collections `2.5.7` 和 Burst `1.8.19`，**不安装 NF.ECS 预览包**。已发布 Core 只依赖 Unity 的 JSON 模块。发布版示例见 [Core 2.1.1 指南](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.1/docs/guides/G002-core-quickstart.md)与 [GAS 2.1.0 指南](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.1.0/docs/guides/G003-gas-quickstart.md)。不要从 `main` 的用户手册复制未发布 API 到已发布项目。

## 本地开发包

适合跟随当前源码、试用快照后端或在不把整个 NF 项目并入宿主的情况下开发。检出包含所需变更的 NF 工作区，在**另一个 Unity 宿主项目**合并如下条目，把路径替换为该工作区的真实绝对路径（Windows 用 `/`，不要在 JSON 里直接写单个 `\`）。Core 单装去掉后两项；Core + ECS 去掉最后一项。也可以在 Package Manager 逐个选择 **Add package from disk…**，指向相应模块的 `package.json`。

`file:` 表示从本地目录读包，后面应填包含 `package.json` 的模块目录，而不是仓库根目录。三条路径都基于同一份检出；不用的模块直接删除它的依赖项。

```json
{
  "dependencies": {
    "com.nexusframework.core": "file:D:/Work/Unity/NexusFramework/Assets/NexusFramework",
    "com.nexusframework.ecs": "file:D:/Work/Unity/NexusFramework/Assets/NexusFramework.ECS",
    "com.nexusframework.gas": "file:D:/Work/Unity/NexusFramework/Assets/NexusFramework.GAS"
  }
}
```

- 已发布 ECS `0.2.0-pre.1` 和候选 ECS `0.2.0-pre.2` 均依赖 Core `2.2.0` 的快照批次、生命周期协调接口及 Entities 相关依赖。不能用 Core `2.1.0` 或 `2.1.1` 替代。
- 当前 GAS `2.2.1` 候选清单精确依赖 Core `2.2.0` 和 ECS `0.2.0-pre.2`。三项一起从可重现的来源安装，不把 `file:` 绝对路径当作团队分发方案。
- 试用 P006 在研源码时，将宿主 Config 的来源指向该工作区的 `Assets/NexusFramework.Config`，并保留 Core `2.2.0` 和上文的 Luban 固定 URL。工作区保留清单版本 `0.1.0-pre.1`，不改 All 和外部 Inventory 的精确依赖；独立读表不添加 ECS、GAS、Content。记录实际源码来源，`file:` 验证不能替代 Git 解析、锁文件和干净宿主验收。
- 如果直接打开 NF 仓库本身，三个模块在 `Assets/` 内，**不要再用 UPM 安装相同程序集**。仓库自带的 [EmberheartDemo 场景](../../Assets/Demo/Scenes/EmberheartDemo.unity)、测试、发布校验菜单和 `Tools/` 不随 Git 子包分发。验证游戏代码可从当前阶段明确标记的 EditMode 证据入手，不将 Demo 的画面或数值视为已验证。

## 第一次编译与冒烟检查

1. 打开 Unity，等待 Package Manager 完成解析；在 `Packages/packages-lock.json` 核对选择的来源（Git 或 local）、版本及传递依赖。Core 单装不应因 NF 导入 ECS 或 Entities；只有使用相应模块时才需要 GAS 或 Luban。
2. 如果业务脚本使用自己的 `.asmdef`，在 **Assembly Definition References** 加入代码直接使用的程序集：`NexusFramework`（Core）、`NexusFramework.ECS`（通用快照）、`NexusFramework.GAS`（GAS）、`NexusFramework.Config`（Config）。当前 GAS 的代码命名空间以实际 API 为准，部分战斗类型位于 `NexusFramework.GAS.ECS`，它不是另一个 UPM 包。生成 Luban 表类的程序集还需引用 `Luban.Runtime`；仅 Addressables 来源的消费方再引用 `NexusFramework.Config.Addressables`。
3. 确认 Console 无 UPM 或 C# 编译错误。在干净场景执行匹配版本的最小示例：Core 看 Carrier 创建、Trait 查询和销毁；ECS 看下一次开帧才查到状态、回执成功；当前 GAS 看角色成功发布、技能实际生效而不只是请求入队。
4. 停止 Play Mode，确认宿主释放架构；再次进入后不继承上一轮句柄、事件订阅或实际战斗状态。要发布 Player，按目标平台单独运行冒烟和存档恢复，不用 Editor 成功代替。

| 现象 | 先检查 |
|---|---|
| UPM 找不到 `com.nexusframework.core` 或 `com.nexusframework.ecs` | 是否显式声明了正确来源的每个 NF 依赖；`?path=` 是否指向正确 `package.json`。不要用删除锁文件来掩盖组合不一致。 |
| 出现重复程序集或同名类型 | 是否同时复制了 `Assets` 源码和安装 UPM 包，或重复导入了一套 `cfg.*` 生成表类。 |
| 能解析却提示找不到 `IIDService`、`RequestCreateGASCarrier` 或 `TryBeginFrame` | 对照锁文件与相应的发布／工作区指南；不要仅添加 `using` 修复版本不匹配。 |
| 业务脚本找不到 NF 命名空间 | 确认包自身先编译成功，再核对业务 asmdef 对代码实际使用程序集的引用。 |

## 升级项目

1. 记录当前 Unity 版本、NF 标签或提交、包锁及基准验收结果，先备份有价值的存档和宿主 manifest。
2. 从 `2.0.0` 到 `2.1.x` 先按[已发布迁移表](https://github.com/FengLiuli/NexusFramework/blob/core-v2.1.0/docs/implementations/I002-core-service-composition.md#api-迁移与-core-示例)调整装配、服务访问和 Carrier 创建；仅升级独立 Core `2.1.0 → 2.1.1` 时仍验证自有 Trait 的恢复逻辑。
3. 从 `2.1.0`／`2.1.1` 升级到 `2.1.2`：Core ID 与数值相关改名见 [Core 迁移表](../designs/D015-core-service-composition.md#公开-api-迁移)；GAS 要更新创建、推进、次帧读取和请求完成检查，见 [G003](G003-gas-quickstart.md)。配置生成同样跟着宿主切换，不能复制旧版桥接文件后假定可运行。
4. 重跑最小示例及自有回归：开关场景、重入 Play Mode、带存档键的 Trait 恢复（若使用）、关键战斗技能、持久状态迁移。保留原版本存档做对照，不把旧运行时句柄作为新存档 ID。

## 发布维护

本节只供维护 NF 包或维护自有 NF 分发版本时使用；项目接入者无需运行发布菜单。

1. 以[发布设计](../designs/D013-package-release.md)确认包清单和精确依赖，将兼容性、版本、变更同步至对应的 `package.json`、README、CHANGELOG 和使用指南。过渡 API 区块通过 `Tools > NexusFramework > Regenerate Transitional API Lists` 生成。
2. 在仓库执行 `Tools > NexusFramework > Validate Packages` 检查元数据，再按[发布检查](../tests/T005-project-verification.md#release-checks)在干净宿主安装拟交付的组合、编译最小示例、验证生命周期和所需目标平台。文本校验不是安装或 Player 验收。
3. 只对实际交付的现行包记录标签与验证结果。已发布 Core/GAS 分别使用 `core-v<version>` 和 `gas-v<version>`；ECS 预览使用 `ecs-v<version>`。菜单不创建或推送标签。
