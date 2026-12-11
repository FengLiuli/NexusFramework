# T013 Config 物品与战斗效果跨领域接入验证

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [工作簿与编译期注册引导](#生成与实际改动范围) | 已完成 | 未发布工作区：两套 Luban 工程通过校验，单表扩展到两表，生成引导可编译且产物可再生。 |
| [两类只读消费方与换源](#unity-验证) | 已完成 | 未发布工作区：两项新增集成用例通过，Config EditMode 共 32 例通过。 |

## 范围

- `NexusFramework.Config` → 配置与数据包 → Luban 行绑定生成、跨领域集成夹具。

验证 [P001 M3](../plans/P001-data-pack-delivery.md#里程碑) 与 [AC-R006-06](../requirements/R006-data-pack-config.md#ac-r006-06-跨模块配置接入)；实际落地见 [I010](../implementations/I010-config-cross-domain-tables.md)。本轮不测试生产 GAS/战斗，不代替 AC-04 的通用工具与 Demo、AC-05 的 Player 平台与成本或 AC-07 的交付源码审查。

## 生成与实际改动范围

环境：Windows，Luban CLI 与 Agent `5.1.0+df34215d2e22035073d1af83d44e3ac0744dc3b3`，Unity `2022.3.62f2c1`，Unity Luban UPM `1.2.0`（`061314200e2f03307c4d90b448e1de7b85431905`）。[本体](../../Tools/ConfigResourcesFixture/luban.conf)与[覆盖](../../Tools/ConfigResourcesFixture/Overlay/luban.conf)工程的 Luban MCP `validate` 均返回 `ok: true` 和 `validated: true`。效果表读取工作簿表头 `ID:string`、`is_void:bool`、`damage:int`、`damage_kind:string`；产物由脚本使用同一份 schema 导出结构绑定。

从仓库根目录运行生成，再用 `--check` 验证一致性：

```bash
python -I Tools/ConfigResourcesFixture/generate.py
```

```bash
python -I Tools/ConfigResourcesFixture/generate.py --check
```

实测：两边导出成功，本体有两种行类型、表包装和静态注册入口；覆盖只出 JSON，登记时不提供行类型。`--check` 的生成内容与现有输出一致。

**从单表到两表的可扩展性复核：** 在临时副本中先只保留原 `items.xlsx` 与其 XML 声明，运行最终版脚本，得到只含 `ItemRow.DeserializeItemRow` 的单表包入口；再添加本体和覆盖 `effects.xlsx` 以及共享 XML 中 `Tbconfigeffectdefinitions` 的声明，重跑原脚本。引导自动新增 `EffectRow.DeserializeEffectRow`；比较前后两阶段 11 个基线 SHA-256，最终生成脚本、5 个 Config 运行时文件（含 asmdef）、两份物品工作簿、既有物品行代码及两份物品 JSON 全部相同。最终脚本 SHA-256 为 `b48e58010e48a698baddf84fd3d166899270dc8c2d9d579669bb63253429ef48`。新增业务消费代码只在独立测试目录；没有修改合并层或添加领域特例。

## Unity 验证

`recompile_status` 返回 `completed`、`failed: false`、空错误列表。用 `run_tests --mode editor --filter NexusFramework.Config.Tests --filter_type assembly --async_tests true` 执行，`test_status` 报告 **32 通过、0 失败、0 跳过**。两项新增用例见 [CrossDomainConfigTests.cs](../../Assets/Tests/ConfigDataPacks/CrossDomainConfigTests.cs)。

| 消费方 | 本体阶段 | 纯数据高优先级覆盖后 |
|---|---|---|
| `ItemDefinitions` → `ItemDefinition` | `core:item.tonic` 堆叠上限 `12`；`core:item.bandage` 为 `6`。 | `tonic` 上限变为 `24`，`bandage` 不变，并新增上限 `8` 的 `com.nexus.resources:item.elixir`。 |
| `EffectDefinitions` → `EffectDefinition` | `core:effect.burn` 伤害 `3`、类别 `fire`。 | `burn` 整行替换为伤害 `7`、类别 `arcane`，并新增伤害 `4`、类别 `ice` 的 `com.nexus.resources:effect.freeze`。 |

两类定义均由已合并的真实生成行映射为 `readonly struct`。同一份导出 JSON 放到 Memory 源时，本体阶段和覆盖阶段的两类定义及键均与 Resources 一致；断言两包两表的四次请求确实由 Memory 源处理。此前的 30 项 Config 用例同时回归通过。未运行 Player 或实际战斗。
