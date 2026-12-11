# T014 Config 正式生成与 Demo 验证

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 模板、正式生成及差异报告 | 已完成 | 未发布工作区：真实工作簿两套工程校验通过，正式 CLI 最终 4 项集成测试通过。 |
| 独立 Demo PlayMode | 已完成 | Unity `2022.3.62f2c1`：通过实际场景的多来源探针。 |

## 范围与执行

验证 [R006 AC-04](../requirements/R006-data-pack-config.md#ac-r006-04-生成与接入)；实现见 [I011](../implementations/I011-config-production-onboarding.md)。环境：Windows、Unity `2022.3.62f2c1`、Luban CLI/Agent `5.1.0+df34215d2e22035073d1af83d44e3ac0744dc3b3`、Unity Luban `1.2.0`（锁定提交 `061314200e2f03307c4d90b448e1de7b85431905`）。本体与覆盖工程 `validate` 均返回 `ok: true` 和 `validated: true`。

从不存在的业务目录执行 `config_data_packs.py init`，写入六个模板文件。运行 `generate Tools/ConfigDataPackDemo/config-pack.json --output-root Assets/ConfigDemo` 后以 `--check` 验证七个正式输出（含归属记录）一致；M2/M3 夹具 `--check` 的十个预期输出一致。执行 `python -I Tools/ConfigDataPacks/test_config_data_packs.py -v`，首轮 3 项通过，覆盖已有输入、再生成、同名手写文件保护及列和键差异。审查后新增中途替换失败回滚用例：复跑 4 项通过，旧 C#、旧 JSON 及旧归属记录完整保留，无部分新产物。真实本体/覆盖 `diff` 列一致，报告追加 `com.nexus.resources:item.elixir` 和覆盖输入未包含 `core:item.bandage`；后者不是运行时删除。

## PlayMode 实测

Unity 编译无错误，使用 `ConfigDemoSceneBuilder.Create` 保存独立 [ConfigDemo.unity](../../Assets/ConfigDemo/ConfigDemo.unity)，没有改全局场景清单。以 `run_tests --mode playmode --filter NexusFramework.Config.Demo.Tests --filter_type assembly --async_tests true` 执行，[场景用例](../../Assets/Tests/ConfigDemoPlayMode/ConfigDemoPlayModeTests.cs) 1 项通过、0 失败。探针确认本体和覆盖各自成功，合并后 3 行，堆叠值 `24 / 6 / 8`，重复登记与类型错误分别诊断为 `AlreadyRegistered` / `WrongRowType`，失败不改行。示例只调用生成的引导，不手写包声明或加载胶水。

本记录不代替 File/Addressables、Mono/IL2CPP Player、成本或独立源码审查。换源的同数据证据见 [T013](T013-config-cross-domain-tables.md)。
