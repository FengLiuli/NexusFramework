# IS002 GAS 官方表格首切验收

基线 `a2cbd4e`，独立工作树，Windows Unity `2022.3.62f2c1`。实现及接入步骤见[实现记录](../implementations/gas-config-onboarding-official.md)。

| 场景 | 实测 |
|---|---|
| 从不存在的目录创建 | 创建 10 文件；手改清单并移除一个覆盖工作簿后重跑，只补 1 件，保留 9 件；再跑创建 0 件，清单和已存在工作簿字节未变。创建 API 不调用 Python。 |
| 校验、生成官方空表 | 显式 Editor 测试通过：使用带空格的输入和输出路径，通过 Editor 工具分别执行源校验、生成、`--check`；六份表 JSON 均为 `[]`。 |
| 真实 Excel 进生产 GAS | 本体等级 3、HP 125.5；同键覆盖后新角色等级 7、HP 240.5。两个角色均读到未覆盖的 Mana 64；`EndFrame` 后回执未完成、已发布 Carrier 数不变，下一次 `TryBeginFrame` 才公开 Carrier 和属性。启动后安装被拒绝。 |
| 坏 ASC 引用 | Excel 中覆盖后的 ASC 找不到目标，官方映射拒绝并产生 `RowNotFound`；结构化诊断精确定位源表、行、列和目标表及键。 |
| 目标属性集废除 | 内存数据包对比：保留有效明细却废除其目标集，映射拒绝并产生 `RowVoided`，定位到首条相关明细。 |

全量 EditMode **657 通过、0 失败、1 跳过**（跳过的是依赖本机 Python/.NET 的显式 Editor 工具试验）；单独用该用例的全名过滤，**1/1 通过**。初次编译缺 ECS 显式引用且 `PackageInfo` 类型歧义，修正后才获得上述结果。日志与 NUnit XML 在本工作树 `Logs/gas-config-official-regression.*`、`Logs/gas-config-official-editor-tool.*`。未运行 PlayMode、Player、独立 UPM 安装或 Editor 菜单手工点击；Editor 测试运行菜单委托的同一实现。

真实表夹具的生成清单（18 个自管文件）也通过独立校验，正常覆盖 schema 经 `diff` 判定兼容：

```bash
python -I Tools/ConfigDataPacks/config_data_packs.py generate Tools/GasConfigOfficialFixture/config-pack.json --output-root Assets/Tests/GasConfigOfficial --check
```

```bash
python -I Tools/ConfigDataPacks/config_data_packs.py diff Tools/GasConfigOfficialFixture/luban.conf Tools/GasConfigOfficialFixture/Overlay/luban.conf
```
