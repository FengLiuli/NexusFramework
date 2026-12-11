# T010 配置数据包 M1 开工验证

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| [两类真实生成行绑定](#生成行绑定) | 已完成 | 未发布工作区（基线 `0e085f2`）：Unity Editor 内成功编译并执行临时验证。 |
| [钉定版本重新解析](#upm-解析) | 已完成 | 未发布工作区：Unity 刷新后，manifest 与锁文件的 URL 和提交哈希一致，没有其他依赖变更。 |

## 范围

- 项目工具链 → Luban → CLI、`Luban.Runtime` UPM 依赖。
- `NexusFramework.Config` → 配置与数据包 → M1 行绑定验证（临时验证，不是正式组件）。

只验证 [P001 M1](../plans/P001-data-pack-delivery.md#里程碑) 的开工条件。未执行 [R006 的交付验收](../requirements/R006-data-pack-config.md#验收条件)，尤其不把临时绑定验证计作注册合并、跨模块或 Mono/IL2CPP Player 的通过结果。

## 生成行绑定

**执行环境**：Windows；Unity Editor `2022.3.62f2c1`，非 Play Mode；Luban CLI `5.1.0+df34215d2e22035073d1af83d44e3ac0744dc3b3`；Editor 已安装 `Luban.Runtime` UPM `1.2.0`，缓存提交前缀 `061314200e`。

**复验步骤**：沿用 [DR002 临时工程口径](../designs/reviews/DR002-config-readiness-review.md#当前工具与生成形状)。两表均用 `mode="map" index="ID"`；物品夹具去掉 `aliases`，效果的 `item_key` 用普通 `string`。本体生成 `cs-simple-json` 行代码与行 JSON；另一个目录使用相同 schema 仅导出覆盖 JSON（`-d json`，无 `-c`）。按原 schema 的 `var` 声明提取 JSON 列名和类型，与本体生成的 `DeserializeItem`、`DeserializeEffect` 强类型方法组配对。把生成 `.cs` 与临时验证入口合在一个文件，使用 Unity Pipeline `run_script` 在 Editor 内编译执行，验证不构造 `cfgm1.Tables`。夹具不入库，不作为正式生成器。

| 检查 | 预期与实测 |
|---|---|
| 同一绑定步骤接两类表 | `core:item.tonic` 的 `stack_limit` 为 `12 → 24`，`core:effect.probe` 的 `damage` 为 `3 → 7`；本体与覆盖的 `item_key` 均保留 `core:item.tonic`。两种输出都能用本体行类型解码。 |
| 校验实际 JSON 列再解码 | 分别加入 `extra`、删去 `is_void`、将 `damage` 从数字换成字符串；校验在解码前拒绝并定位对应列。 |
| 使用 Unity 已装运行时 | `run_script` 返回 `success: true`、`diagnostics: []`；结果包含 `Item 12->24; effect 3->7; columns extra, is_void, damage rejected; Luban.Runtime`。 |
| 可空列的导出形状（单独 CLI 验证） | 给物品表加 `price`，类型为 `int?`。未赋值行的 `tbitem.json` 省略该键，有值行输出 `"price": 15`；生成的 `DeserializeItem` 把缺键或显式 JSON `null` 读为空值。检查了生成代码，未在 Editor 执行这一用例。 |

没有实现或运行 `TableModel`。此轮未验证生成器集成、复杂字段或可空列的 Config 运行时支持、包级顺序、表级提交、合并后引用诊断、数据源、Player 或裁剪。

## UPM 解析

[I007](../implementations/I007-luban-runtime-pin.md) 已将 manifest 钉到 `061314200e2f03307c4d90b448e1de7b85431905`。Editor 的 `package_list --scope installed --offline true` 确认 Git 包 `1.2.0` 正在从 `Library/PackageCache/com.code-philosophy.luban@061314200e` 使用；原锁的 `hash` 与钉定值相同。

**首次检查：未执行重新解析。** 当时主动刷新未获权限，离线清单只证明 Editor 已装相同提交，锁文件仍为旧裸 URL。

**刷新后复核：通过。** 用户在 Unity 刷新后，`Packages/packages-lock.json` 中 Luban 的 `version` 与带提交的 manifest URL 一致，`hash` 仍为 `061314200e2f03307c4d90b448e1de7b85431905`。与基线 `0e085f2` 比较，锁文件只变更该包的 URL，未升级任何依赖。
