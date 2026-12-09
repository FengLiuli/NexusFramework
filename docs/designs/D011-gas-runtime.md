# D011 GAS 运行时设计

## 内容清单

最后编辑版本：2.0.0

核对基准：GAS `2.0.0`，工作区源码基于 `43649f9`；行为验证见[项目测试](../tests/T005-project-verification.md)。P002 后的 GAS 装配与 Tag 域归属以 [D015](D015-core-service-composition.md#托管回归与-gas-适配) 为准。

| 内容 | 状态 | 依据 |
|---|---|---|
| 架构与数据边界 | 已完成 | `43649f9`：GASArchitecture 与 WorldService 的组装及清理路径。 |
| 运行管线 | 已完成 | `43649f9`：WorldService 注册表、AbilityService 与 EffectService 源码；仅确认设计描述。 |
| 配置与限制 | 已完成 | `43649f9`：ConfigModel、默认 loader 和已知问题的静态核对。 |

## 范围

- NF.GAS → 架构与 ECS 调度
- NF.GAS → Carrier、Tag 与桥接
- NF.GAS → Ability 与 Timeline
- NF.GAS → Effect、Attribute 与 MMC
- NF.GAS → Cue 与事件

## 架构与数据边界

GAS 在 Core 的架构内组合 Model、Service 和配置加载器。`WorldService` 创建独立 ECS World，接入 Unity PlayerLoop，并安装 FixedStep 逻辑组和 Simulation 中的显示/事件转发组。托管层发起操作、维护配置和映射；高频状态由 ECS 组件、Buffer 和系统组持有。`WorldService.Run/Stop` 更新服务标志，不应据此认定 PlayerLoop 已停止更新。

`GASArchitecture.CreateGASCarrier` 同时创建 Core Carrier 和 ASC Entity；ASC 像宿主一样容纳属性集、效果、能力和固定/临时 Tag 等 Buffer。可选 `GameObject` 绑定由 `GASEntityMapModel` 管理，通过 `IGASEntityResolver` 注入 Cue 与目标捕获逻辑。`DestroyGASCarrier` 解绑映射、释放 ASC 属性数组、销毁 ASC Entity，再销毁 Carrier；它不会遍历独立的 Ability、Effect 实体，不能视为整角色清理，尤其不能假定待处理的激活请求会自动取消。存在全局 `GASInternalBridge` 清理路径，不应仅凭 World 独立推定所有扩展状态在多 World 下均已隔离。

## 运行管线

| 模块 | 请求与数据流 | 设计边界 |
|---|---|---|
| Ability / Timeline | `AbilityService` 授予、请求激活/取消/结束；系统按状态和 tick 执行逻辑。Timeline 用 Track、Clip、Task 表示时序，目标捕获可接入桥接。 | 请求提交不等于已激活；观察逻辑组推进后的状态。 |
| Effect | 公共入口 `EffectService.ApplyEffect` 提交施加请求；随后由 ECS 处理实例化、施加检查、激活/停用、持续与周期 tick、堆叠、移除和销毁，移除不经 `EffectService` 的公开 API。 | 区分 Instant 与持续效果；应用所需 Tag、免疫检查与 Cue 反馈不是同一项。 |
| Attribute / MMC | 属性集由 ASC 持有；Modifier 指定运算，MMC 提供强度，当前值由属性系统对标脏数据重算。 | 区分 BaseValue 和 CurrentValue；不要把效果请求返回当作属性已更新。 |
| Tag | `EcsTagService` 实现 Core 的 `ITagService` 接口，固定与临时 Tag 分量写入 ASC；从配置层级烘焙查找，以 `gas.tag` 维护显式 Code。 | 与 Core Tag 的数字域隔离；访问未注册配置键或无有效 ASC 时，不假设能写入。 |
| Cue / 事件 | Cue 由 ECS 显示组处理开始、更新、结束和销毁，`SEventForwarder` 转到托管事件。 | 游戏判定不以表现执行作为唯一证据；依赖对象绑定的 Cue 需提供有效 GameObject。 |

## 配置与限制

`ConfigModel` 为运行时查询入口；可编程注册，也可接入宿主提供的加载器。带 ASC 配置 ID 的 `CreateGASCarrier` 读取等级、固定 Tag、属性集和初始能力；缺少 ASC 配置时返回骨架，缺少引用属性集时跳过该项。配置契约及生成边界见 [Luban 配置桥接](D012-luban-integration.md)。

默认 `JsonConfigLoader` 并未实现完整的效果、能力、Cue、MMC 反序列化。应用条件系统仍为占位且不在 `WorldService` 的施加检查组注册；免疫阻断有实现，但触发免疫 Cue 的分支仍是 TODO。`CueHelper` 的类型 Code 和参数类型查询不能当作完整配置查询；编辑器的 `GeneralGasChoiceHelper.AttrSets()` 仍返回空列表，不代表运行时没有属性集。验证这些路径时，不以绕过占位的 Demo 或测试配置代替实际结果。

源码导航见 [GAS 组件入口](../implementations/I001-current-source-entrypoints.md#gas)。
