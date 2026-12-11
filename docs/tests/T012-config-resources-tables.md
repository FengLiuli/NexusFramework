# T012 Config Resources 表切片验证

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| Excel 工程校验与产物再生 | 已完成 | 未发布工作区：Luban Agent 校验两份工作簿通过，CLI 再生成与工作区输出一致。 |
| Editor Resources 集成与 Memory 回归 | 已完成 | 未发布工作区：Unity 编译通过，5 项 Resources 验证及 25 项 Memory 回归通过。 |

## 范围

- `NexusFramework.Config` → 配置与数据包 → `ResourcesDataPackSource`、`TableModel` 的真实生成行集成。

关联 [I009 实现记录](../implementations/I009-config-resources-tables.md)、[P001 M2](../plans/P001-data-pack-delivery.md#里程碑)；验证 [R006](../requirements/R006-data-pack-config.md) 中注册合并与拒绝诊断的 Resources 路径。单个物品领域夹具加换源一致性，不计作两领域或模板、Demo 的全量验收。

## Excel 工程与再生

执行环境：Windows，仓库 Luban CLI `5.1.0+df34215d2e22035073d1af83d44e3ac0744dc3b3`，Unity `2022.3.62f2c1`，Luban Unity `1.2.0`（`061314200e2f03307c4d90b448e1de7b85431905`）。将 Luban MCP `validate` 分别作用于[本体配置](../../Tools/ConfigResourcesFixture/luban.conf)和[覆盖配置](../../Tools/ConfigResourcesFixture/Overlay/luban.conf)的 `client` 目标：均返回 `ok: true`、`validated: true`。`get_schema` 对照确认两份 Excel 输出相同的 `ID:string`、`is_void:bool`、`stack_limit:int`；本体索引为 `ID`，数据文件名为 `tbconfigresourcesprobe`。

编辑工作簿后，从仓库根目录运行：

```bash
python -I Tools/ConfigResourcesFixture/generate.py
```

复核生成内容、不改工作区输出：

```bash
python -I Tools/ConfigResourcesFixture/generate.py --check
```

实测：两个导出均成功，本体三份 C# 及两包 JSON 共五个输出比对一致。覆盖流程没有生成额外行类型。

## Unity 验证

`recompile_status` 报告 `completed`、`failed: false`、无错误。以 `run_tests --mode editor --filter NexusFramework.Config.Tests --filter_type assembly --async_tests true` 执行，`test_status` 返回 **30 通过、0 失败、0 跳过**。新增用例在 [ResourcesDataPackSourceTests.cs](../../Assets/Tests/ConfigDataPacks/ResourcesDataPackSourceTests.cs)。

| 用例 | 实际结果 |
|---|---|
| 编辑器读取真实生成行 | 注册本体得到 2 行，`core:item.tonic` 上限 12；高优先级纯数据覆盖后为 3 行，上限变为 24，原 `core:item.bandage` 保留，新增 `com.nexus.resources:item.elixir`。 |
| 换源 | 同一份 Luban 导出数据经 Resources 与 Memory 注册后，行键、废除值和上限一致；测试复用同一个行绑定。 |
| 空、缺、JSON null | 缺资源诊断 `MissingTableData`；`[]` 成功注册空表；`null` 诊断 `InvalidTableData`。 |
| 坏文本与定位 | 缺少数组闭合括号的覆盖资源诊断 `LoadFailed`，消息含资源路径；本体借出行和计数不变，后续正常覆盖可注册。 |
| 无效资源定位参数 | 默认包 ID、含目录成分和扩展名的数据名在查找前被拒绝。 |

未执行：Player 排除测试资源的构建检查、Mono/IL2CPP、文件与 Addressables 适配、正式生成引导及其他 R006 交付项。切片不引入额外 JSON 解析器，测试不代表对所有格式错误的拒绝证明。
