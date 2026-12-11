# GAS 效果 Tag 条件：独立生产宿主验收

**基线 14 项全部失败；迁移后，生产专项 17 项、旧宿主 `EffectTagTests` 8 项全部通过。** 最终启用图形设备的 EditMode 全组为 239 项通过、0 项失败。

## 基线环境与复跑

Windows，Unity `2022.3.62f2c1`，工作树 `sleepy-engelbart-e495c2`，HEAD `493d8071b9aac831f8a74af9472815b2b8342387` 加未提交测试探针，生产代码未改。通过该工作树自身的 `-projectPath` 执行 `-batchmode -nographics -runTests -testPlatform EditMode -testFilter 'EffectTagConditionUsesTargetTags|ApplicationConditionChecksRemainingSources'`，程序集 `NexusFramework.Tests`。未使用协调工作区的测试结果。

首次编译因项目的 NUnit 不支持 `Assert.Multiple`（`CS0117`）停止，未执行任何测试。改用顺序断言后，第二次编译并执行全部 14 项。原始证据保存在该工作树的 [`Logs/gas-tag-conditions-baseline.xml`](../../Logs/gas-tag-conditions-baseline.xml) 和 [`Logs/gas-tag-conditions-retry.log`](../../Logs/gas-tag-conditions-retry.log)，这些本地日志不纳入版本控制。

## 用例与结果

目标条件为 `all=[父级标记]`、`any=[冷却或元素]`、`none=[父级保护]`；用子标签作为实际标记和保护，来源持有相反条件。探针效果激活时，目标 HP 应从 `40` 变为 `49` 并获得探针授予 Tag；持续条件不满足时，HP 不变且效果存留。下表列的是各用例首个失败信号，同一用例中后续断言不计为已验证。

| 条件 | 满足组合 | 缺 `all` | 缺 `any` | 命中 `none` |
|---|---|---|---|---|
| `ConfApplicationRequiredTags` | 应激活；缺旧缓冲异常 | 应拒绝；HP `49` | 应拒绝；HP `49` | 应拒绝；HP `49` |
| `ConfEffectImmunityTags` | 应拦截；HP `49` | 应通过；缺旧缓冲异常 | 应通过；缺旧缓冲异常 | 应通过；缺旧缓冲异常 |
| `ConfOngoingRequiredTags` | 应激活；HP `40` | 应保留但未激活；缺旧缓冲异常 | 应保留但未激活；缺旧缓冲异常 | 应保留但未激活；缺旧缓冲异常 |

多来源的两个用例都通过了施加前的 Tag 快照断言：撤固定来源后，效果授予的同一子 Tag 仍在；撤最后一个效果来源后，该 Tag 消失。随后用同一父级条件提交瞬时伤害：仅保留效果来源时，预期 HP `31`，实际记录缺旧缓冲异常；移除最后来源后，预期拒绝伤害并保持 HP `40`，实际 HP `31`。

8 个异常栈分别进入生产调度的 `SCheckApplicationRequiredTags`（2）、`SCheckImmunityTags`（3）、`SCheckEffectActive`（3），均调用旧 `AscEvaluateTagRequirement`；报错为 `ArgumentException: A component with type:NexusFramework.GAS.ECS.BFixedTag [Buffer] has not been added to the entity.` 这验证了失效不只是标签映射未命中，也会在读取生产实体没有的旧缓冲时抛异常。

## 修复后复测

同一工作树包含已授权的四处 ECS 源码改动，使用 `-batchmode -nographics -runTests -testPlatform EditMode -testFilter 'NexusFramework.GAS.Tests|NexusFramework.ECS.Tests'`。本地证据为 [`Logs/gas-tag-conditions-fixed.xml`](../../Logs/gas-tag-conditions-fixed.xml) 和 [`Logs/gas-tag-conditions-regression.log`](../../Logs/gas-tag-conditions-regression.log)。专项计数包含在模块结果中，不另累加。

| 过滤组 | 通过 | 失败 | 跳过 / 不确定 |
|---|---:|---:|---:|
| 生产宿主：三个条件 × 四种目标状态 | 12 | 0 | 0 / 0 |
| 生产宿主：撤固定来源、再撤最后效果来源 | 2 | 0 | 0 / 0 |
| 旧宿主：`EffectTagTests`（含新增持续条件正反例） | 8 | 0 | 0 / 0 |
| GAS 命名空间 | 186 | 1 | 0 / 0 |
| ECS 命名空间 | 49 | 0 | 0 / 0 |

在条件命中与不命中的每个用例中，HP、授予 Tag 和持续实体断言均通过。仅剩效果来源时，父级条件仍允许伤害（HP `31`）；撤最后来源后拒绝伤害（HP `40`）。旧宿主持有子标签时，依旧满足父级持续条件；无标签时效果仍在但未激活。

无图形全组的唯一失败是 `EditorWorkflowTests.SettingsWindow_Opens_WithoutError`：`No graphic device is available to initialize the view.` 失败栈位于 `EditorWindow.GetWindow`，不经过战斗检查器。移除 `-nographics` 后原 236 项全通过。审查后增加 3 项同帧测试：在已发布快照仍无子标签时，同帧提交目标标签与效果，分别断言施加、免疫、持续按实时标签判定，三项通过。

最终图形模式使用同一全组过滤器（仅移除 `-nographics`）：GAS 190 项、ECS 49 项，合计 239 项通过，0 失败、跳过或不确定；生产专项 17 项与旧宿主 8 项均已包含。证据为 [`Logs/gas-tag-conditions-final.xml`](../../Logs/gas-tag-conditions-final.xml) 和 [`Logs/gas-tag-conditions-final.log`](../../Logs/gas-tag-conditions-final.log)。

## 未验证

未执行 Play Mode、Player 或独立 UPM 安装。持续条件检查时点未改变，不验证逐帧重新检查；专项正反例也不借用驱散结果。
