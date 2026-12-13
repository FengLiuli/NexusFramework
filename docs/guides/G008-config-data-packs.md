# G008 从 Excel 接入独立 Config

**外部 Unity 项目优先使用 [GitHub URL 安装](G001-install-and-release.md#install)**。本地路径仅供源码联调；Inventory 和 All 不在本次远程安装范围。

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 从空目录生成并用 Resources 或 File 读取 | 已完成 | 未发布工作区：[T014](../tests/T014-config-production-onboarding.md)、[T015](../tests/T015-config-file-source.md) 验证。 |
| 本地 Addressables | 已完成 | 未发布工作区：[T017](../tests/T017-config-addressables-source.md) 验证。 |

## NF.Config 在游戏里负责什么

NF.Config 用来读取**定义和游戏规则**，例如物品堆叠上限、武器基础伤害和关卡参数。Excel 是源文件，Luban 在开发时导出 C# 行类型、JSON 与注册入口；游戏启动时 Config 校验并合并各来源，业务只读取最终定义。当前世界有几件物品、战斗中剩余多少 HP、玩家存档如何保存，仍由各自的游戏系统负责，不写回配置表。

**新项目先用 Core + Config + Resources 走通一张本体表。** 不需要先接 GAS、ECS、内容包编排或 Addressables。等确实需要外置数据或资源目录时再换数据源，不改读表和合并规则。

本指南适用于当前源码中的 `NexusFramework.Config`，不是已发布的独立 UPM 包。在自己的 Unity 工程中，用同一工作区版本的 Core（`Assets/NexusFramework`）和 `Assets/NexusFramework.Config`，并配置[仓库 manifest](../../Packages/manifest.json) 中锁定的 `Luban.Runtime`。生成需要 Python 3.10+ 与 .NET 8 运行时；在项目根保留 `Tools/ConfigDataPacks`、`Tools/Luban`、`Tools/Luban.Agent` 的相对布局，整目录引入而不是只复制 DLL。

### 本地 UPM 安装（未发布）

GAS 的 Config 适配层和 Config 的 Addressables 来源均随各自功能包交付，不需要单独安装。2026-12-13 在 Windows Unity `2022.3.62f2c1` 的三个独立临时项目中，锁文件和编译程序集符合预期；两个独装进程超时，整批未签收。

| 项目及证据名 | 依赖与编译结果 | EditMode XML | Unity 退出码 / 总耗时 |
|---|---|---|---|
| `GasOnly` | 本地 Core、ECS、GAS；未安装 Config 或 Luban，未编译 GAS.Config | 1/1 通过 | 超时 / 360.25 秒 |
| `Gas` → `GasExplicit` | 联装 Config `0.1.0-pre.1` 和 Luban 后自动编译 GAS.Config | 模板校验、生成及 `--check` 1/1 通过 | 0 / 220.57 秒 |
| `Gas` → `Gas` | 同一联装项目，无 Addressables 适配程序集 | 官方 9 项、探针 10 项通过；仅跳过已单跑的显式用例 | 0 / 75.86 秒 |
| `Config` | 本地 Core、Config、Luban；无 GAS、ECS、Addressables，未编译 Config.Addressables | 48/48 通过 | 超时 / 360.09 秒 |

本机证据保留在 `%TEMP%\NFupm-six-1213a`，含同名 `.xml`、`.json`、`.log` 和项目锁文件。`inputs.json` 的 2,143 个输入不含 `.rsp`；只有联装项目的 Bee 编译响应文件含 `NF_CONFIG_AVAILABLE`，包括 `NexusFramework.GAS.Config.rsp`。脚本每组限时 360 秒，超时继续其余组，最终返回 1。未验证主工程源码编译、跨机安装或本轮安装 Addressables 后的正向路径。

源码接入仍按上文操作。选择本地包时，**同一程序集只装一次**：在另一个项目根建 `Local`，复制下表所需的完整目录（保留 `.meta`），以包名作为目标目录名。把每个包名和对应的 `file:../Local/<包名>` 加入项目 `Packages/manifest.json` 的 `dependencies`，不要另外将这些源码放到该项目的 `Assets`。运行时 asmdef 保持 `autoReferenced: false`，消费方显式引用使用的程序集。

| 场景 | 本地包来源与目标 | 直接依赖 |
|---|---|---|
| 基础 | `Assets/NexusFramework` → `com.nexusframework.core`；仓库锁定提交 `061314200e2f03307c4d90b448e1de7b85431905` 的 Luban Unity 包 → `com.code-philosophy.luban` | 使用同一工作区的 Core `2.1.3-pre.1` 与 Luban `1.2.0`，不要仅凭版本号判定提交一致 |
| 独立读表 | `Assets/NexusFramework.Config` → `com.nexusframework.config` `0.1.0-pre.1` | Core、Luban；不需要战斗包 |
| 可选战斗适配 | 另复制 `Assets/NexusFramework.ECS` → `com.nexusframework.ecs`、`Assets/NexusFramework.GAS` → `com.nexusframework.gas` | 保留 GAS 的 `Integrations/Config` 和 Editor 模板。联装 Config 后引用 `NexusFramework.GAS.Config`，独装 GAS 只需 Core、ECS 及相应 Unity 依赖，不需要 Config 或 Luban。 |

UPM 模式由 `com.nexusframework.config` 的 Version Define 启用 `NF_CONFIG_AVAILABLE`，不要复制主工程的 `Assets/csc.rsp`。只有把 GAS 和 Config 都作为 `Assets` 源码引入时，才需要按本仓库示例在项目根 `Assets/csc.rsp` 加 `-define:NF_CONFIG_AVAILABLE`，不要覆盖已有编译参数。移除 Config 源码时同步移除这一行。包编排在 `Assets/NexusFramework.Content`，不参与独立读表。

本地清单版本不代表发布。Unity 自带模块及 Entities、Collections、Burst、Mathematics 等仍需对应的 Unity 包源或缓存。生成工具不在运行时包内，需另备上文三套工具。可从[独立宿主生成脚本](../../Tools/verify-config-upm.py)输出的 `Config`（不装 Addressables）、`GasOnly`（不装 Config、Luban）、`Gas`（联装，运行正式表测试）项目查看完整 manifest；测试框架、测试程序集及夹具不是生产安装要求。具体复验见 [R005](../requirements/R005-luban-ai-toolchain.md#本地包跨机复验)。

### 独立宿主的版本与关闭约束

本次[独立宿主复验](../designs/D017-architecture-deferred-shutdown.md#独立宿主与外部协调接口)使用同一工作区 Core 与 Config 源码，保留原 asmdef 名称；不需要 ConfigDemo 脚本、ECS 或 GAS。不要把历史 Core 标签当成同一工作区的 Core：Config 用到了当前 Core 的内部生命周期入口。测试用的两份 `tbconfigdemoprobe.json` 不是业务依赖，可放到任意 `Resources/DataPacks/{packId}/` 下，确保资源逻辑路径唯一。

只实现 `IArchitecture` 也能初始化、注册和读取，但宿主须自行保证整包注册返回前不清理模型。需要在数据源回调中请求关闭时，优先继承 `Architecture`；自行协调的旧宿主须在 `IsClosing` 标记后拒绝新注册，并等最外层 `ProtectExecution()` 退出再执行清理。不要把排队回执当作已经关闭。

## 建表并生成

以下命令从仓库根执行，先在 `Tools/MyConfig` 创建独立工作簿工程：

```bash
python -I Tools/ConfigDataPacks/config_data_packs.py init Tools/MyConfig
```

- 在 `Data/items.xlsx` 修改本体行，在 `Overlay/items.xlsx` 修改覆盖行。模板用 `core` / `com.nexus.resources` 举例；真实工程请为新来源使用自己的 `packId`。`Tables.xml` 显式登记表，从 Excel `##var` / `##type` 读取列。当前生成器支持非空 `string`、`bool`、`int`，要求 `ID:string`、`is_void:bool`，表使用 `mode="map" index="ID"`。
- `config-pack.json` 是构建输入，不交给 Config 运行时。用它设置来源 ID、优先级、`luban.conf`、目标和输出目录。覆盖使用完整行、保留原键，不重复生成本体行类型。不同工程并用时设置独立的 Luban `topModule` 与表数据名，避免 C# 或 Resources 路径冲突。

```bash
python -I Tools/ConfigDataPacks/config_data_packs.py generate Tools/MyConfig/config-pack.json --output-root Assets/MyConfig
```

将生成的 C# 与消费代码放入同一宿主 asmdef，显式引用 `NexusFramework`、`NexusFramework.Config` 和 `Luban.Runtime`。示例 `Resources/DataPacks` 的相对布局只适用于 Resources；`FileDataPackSource` 的根目录直接指向 `DataPacks`。不要手动改生成文件；`--check` 可验证输出，所有权检查会拒绝改写手写或已编辑文件。移除旧表时先处理提示的过期产物再生成。

## 注册并检查

参考 [独立 Config Demo](../../Assets/ConfigDemo/ConfigDemoRunner.cs)：把 `TableModel` 注册在现有游戏架构中，等 `Initialize()` **返回后**再调用生成的 `ConfigPackRegistration.RegisterAll(model)`；不要在架构的 `OnInit` 中注册数据包。这段最小示例使用未改名的模板，在游戏入口场景挂上 `GameBootstrap`，将此文件与生成代码放在同一 asmdef：

```csharp
using System;
using NexusFramework;
using NexusFramework.Config;
using UnityEngine;
using configdemo;

public sealed class GameBootstrap : MonoBehaviour
{
    private GameArchitecture mGame;

    private void Start()
    {
        mGame = new GameArchitecture();
        mGame.Initialize();
        var model = mGame.GetModel<TableModel>();

        // 示例将这些配置全部视为必需，失败时不启动依赖它们的玩法。
        foreach (var pack in ConfigPackRegistration.RegisterAll(model))
        {
            if (!pack.Accepted)
                throw new InvalidOperationException(pack.Diagnostic.Message);
            foreach (var tableResult in pack.Tables)
                if (tableResult.Status == DataPackTableStatus.Failed)
                    throw new InvalidOperationException(tableResult.Diagnostic.Message);
        }

        var items = model.GetTable<DemoItemRow>("tbconfigdemoprobe");
        if (items == null || !items.TryGet("core:item.tonic", out var tonic))
            throw new InvalidOperationException("Missing required potion definition.");
        Debug.Log($"Potion stack limit: {tonic.StackLimit}");
    }

    private void OnDestroy() => mGame?.Dispose();

    private sealed class GameArchitecture : Architecture
    {
        public override string ArchitectureType => "Game";

        protected override void RegisterComponents()
        {
            RegisterCoreDefaults();
            RegisterModel(new TableModel(new ResourcesDataPackSource()));
        }
    }
}
```

模板同时登记本体和覆盖时，药水的堆叠上限为 `24`；若只保留 `config-pack.json` 中 `core` 的登记并重新生成，则为 `12`。改用自己的表后，使用对应的生成行类型与数据名。实际项目由物品模块把生成行转换成自己的物品定义；背包数量、拥有者等运行中状态独立管理。可选内容可按项目策略记录诊断并继续，但同包其他表成功不代表必需表就绪。

切换源只换 Model 默认源或为注册传入显式源：`ResourcesDataPackSource` 适合随构建发布的配置，`FileDataPackSource` 适合宿主已指定的本地数据目录，Memory 只适合调用方已准备好 JSON 节点的场景，不是其他源必须经过的缓存。

```bash
python -I Tools/ConfigDataPacks/config_data_packs.py diff Tools/MyConfig/luban.conf Tools/MyConfig/Overlay/luban.conf
```

`diff` 报告列与行键差异，不兼容的覆盖列拒绝；覆盖输入中没有某个本体键，不代表删除，要废除仍须同键完整行和 `is_void = true`。本期验证了 Windows x64 Mono Player；IL2CPP 验证已取消，未运行，不声明兼容。见 [P001](../plans/P001-data-pack-delivery.md)。

## 使用 Addressables

仅使用这个来源的宿主需要安装 `com.unity.addressables`（`[1.22.3,2.0.0)`）并引用 `NexusFramework.Config.Addressables`。未安装时该程序集由版本约束排除。先由宿主加载 Catalog 并取得 `IResourceLocator`，在 Unity 主线程用它创建 [`AddressablesDataPackSource`](../../Assets/NexusFramework.Config/Integrations/Addressables/AddressablesDataPackSource.cs)。将 Luban JSON 作为 `TextAsset` 发布：默认地址为 `DataPacks/{packId}/{dataName}`（不带扩展名），或在创建时传地址映射。

按本次要注册的包和表调用 `PreloadAsync(packId, dataName)` 并等待全部完成，再把这个实例显式传给生成的 `RegisterAll(model, source)`。预取完成只表示结果已确定；检查每个表的注册结果，区分缺地址和加载失败。适配器复制文本后释放资产句柄，注册后可 `Dispose` 丢弃暂存输入；宿主持有的 Catalog 和其他句柄由宿主自行管理。实测仅覆盖 [本地 Catalog](../tests/T017-config-addressables-source.md)，不是远程或热更承诺。
