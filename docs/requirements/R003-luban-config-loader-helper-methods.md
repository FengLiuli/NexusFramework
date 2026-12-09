# R003 GAS 配置类型映射

## 内容清单

最后编辑版本：2.0.0

| 内容 | 状态 | 依据 |
|---|---|---|
| 运行时类型映射契约 | 已完成 | `43649f9`：对照 Ability/Cue 服务注册、类型工厂和生成器；确认契约与源码描述，不等同于真实表验收。 |
| 用真实表验证全部映射 | 未开始 | [T005](../tests/T005-project-verification.md#luban-checks) 只有分项证据。 |

## 范围

- NF.GAS → 配置与代码生成

## 目标与边界

GAS 生成器须能将表中的逻辑和参数映射到宿主注册的 Ability、AbilityTask、Cue 和 MMC 类型。注册应先于转换；类型查找失败不代表表行可执行。GAS 的运行时类型不依赖 `cfg` 的生成程序集；具体表的转换由宿主桥接实现。详见 [D012](../designs/D012-luban-integration.md)。

## 验收条件

### AC-R003-01 类型和参数可定位

初始化包含目标类型的宿主后，用已注册名称查到预期类型与参数类型；例如 `ALApplyEffect` 对应 `XParamEffectIDs`。对注册范围内的 `TaskDoNothing`，泛型基类提供 `XParamNone`；旧版「AbilityTask 参数必为 null」已过时。未知名称不得被当成可执行逻辑。

### AC-R003-02 生成与行为一致

从配套的表生成桥接后能编译；传入已知字段的最小样例，验证转换值并执行代表性的 Ability、Task、Cue 和 MMC。生成文件存在与配置行为通过分别记录。原要求及旧验收口径见 [2.0.0 快照](https://github.com/FengLiuli/NexusFramework/blob/gas-v2.0.0/docs/requirements/R003-luban-config-loader-helper-methods.md)。
