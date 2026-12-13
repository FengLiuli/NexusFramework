# T025 P004 属性绑定、持续 Cue 与技能参数桥接

受测范围：Windows Unity `2022.3.62f2c1`，协调工作树 `f70b89b` 加 T024 的重复施法补丁及本轮改动。实现分别见[绑定与桥接](../implementations/p004-binding-and-ability-param.md)、[持续 Cue](../implementations/p004-duration-cue.md)。下列文件名均相对本地 `Logs/`，不是版本控制内资产。

| 场景 | 修复前 | 修复后 |
|---|---|---|
| 绑定初值与跨宿主重绑 | 已发布 30，初值仍为 -1 | 初次读到 30；换到同号角色的新宿主后读到 50，旧宿主扣费不串入，新宿主在发布后更新到 43。 |
| 重复绑定与解绑 | 解绑后竟收到 23 | 重复绑定、重复解绑后不再响应属性变化。 |
| Luban 技能映射 | `cfg.ALApplyEffect.Param.IDs` 中的 17、23 均丢失 | 执行正式生成器后，实际生成的映射方法保留两个 ID。此次不等同于旧示例表全部具备运行时逻辑。 |
| 持续 Cue | 生产 World 内 `GameplayCueBase.Play` 使用未绑定的 EntityManager，抛 `NullReferenceException` | 真实效果从另一角色施加到有表现对象的目标；启动、结束各一次，目标对象均正确，持续中不提前结束。未覆盖销毁途中强制终止或对象池复用。 |

修复前 `p004-bind-bridge-red.xml` 三项失败，修复后 `p004-bind-bridge-green.xml` 3/3；持续 Cue 修复前 `p004-duration-cue-red.xml` 失败，日志已记录测试结束，退出滞留的自有进程已停止。修复后包含旧宿主和生成器在内的 `p004-duration-cue-green.xml` 14/14。各轮不累加。

## 后续：持续 Cue 强制终止（R013 E）

`ProductionGASRegressionTests.DurationCueTerminatesOnceOnBoundActor` 通过生产宿主给另一角色施加无限期效果。`Dispel` 用父标签驱散，`DestroySource` 和 `DestroyTarget` 分别销毁来源和目标 ASC，`DisposeHost` 直接释放仍有活动效果的宿主。前三项在宿主退出前检查效果与 Cue 实体均已回收；四项在退出后检查启动、停止、移除均只命中绑定的目标一次，销毁一次。此组不验证对象池复用，不计入下方历史联验。

修复前 `p004-stop-red.xml` 通过 3/4。仅 `Dispel` 失败：效果已销毁，目标已收到停止，但 Cue 实体仍存在。`DurationCueStartsAndStopsOnceOnBoundActor` 另补自然到期后的解绑、销毁次数与实体回收断言。修复后在 `p004-export-red.xml` 中上述五例全部通过，另外两处失败属于 Editor 导出。

## f52c54c 后续联验

`Logs/p004-export-red.xml` 的 31 项里 29 项通过，默认路径找不到脚本、退出码 17 未按错误报告。按 [IS003](../issues/IS003-luban.md) 调整后，`Logs/p004-closure-all.xml` 中 EditorWorkflowTests 5/5，包括带空格和 & 的自定义目录、双路输出及 0/17 退出码。测试使用临时脚本调用同步入口；未手动操作异步菜单。全量 690 通过、0 失败、1 显式跳过，含持续 Cue 五例和 Core 引用相关 48 例，不含独立树 Inventory。唯一跳过的 `EditorToolsValidateAndGenerateEmptyProject` 单跑 1/1 通过（`Logs/p004-closure-explicit.xml`）。

## 异步导出与效果授予技能增量

`f52c54c` 加工作区改动，Unity EditMode `Logs/p004-async-grant-repeat.xml`：EditorWorkflowTests、ProductionGASRegressionTests、EffectPipelineTests 共 63/63，退出码 0。首轮 62 项未编入授予用例且清理阶段异常退出，随后编译冲突的一轮无 XML，均不计入结果。

- 临时脚本走菜单与窗口共用异步入口，连续两次调用拒绝重入，首次退出 17 后允许重试，第二次退出 0 并创建指定目录，三次调用只启动两个进程。未手动点击菜单。
- 生产宿主中 8 帧效果授予技能 13，目标激活一次，Mana 30 → 23，来源保持 30；到期后效果与临时技能实体均回收，原技能 11、12 实体保留。配置由测试直接注册，不代替真实表格映射验收。

## 默认 JSON 与编辑辅助

主树 Unity 2022.3.62f2c1 在线 EditMode：修正配置结构体与 ECS 实例的转换后，`Logs/is002-json-choices.json` 29/29（ConfigLoader 7、ConfigWorkflow 3、GasChoice 3、XParamFiller 16），`Logs/is002-production.json` 47/47。两轮均在重载保护改动前执行。

`ConfigLoaderTests.JsonReloadPreservesInvalidEntriesAndReplacesValidOnes` 的单文件与目录两例已在下述集中验收中通过，验证空白或坏数据保留原配置，有效数据更新对应条目。不计入前述历史结果。

## 2026-12-13 主树集中验收（f52c54c + 工作区）

Unity 2022.3.62f2c1 在线编辑器串行执行 EditMode。发现 766 个不同完整名，按各自最后一次结果去重为 **766 通过，0 失败、跳过或不确定**。并非单轮全绿：首轮 761/765，Pipeline 跨域后明细不全；修正后全量 764/765（373.54 秒），唯一失败为 `ConfigWorkflowTests.JsonComponentsApplyMagnitudeAndChargeAbilityWithCooldown`。补齐测试宿主属性集预注册并断言成功，复编后该组 4/4，未再重跑全量。唯一 Explicit `EditorToolsValidateAndGenerateEmptyProject` 单跑 1/1。

- 集成修正：`ExternalHost.Tests` 补 `Unity.Collections` 引用解决 DC0061；移除效果查询的 `WithAny` 预筛，由 `Allows` 检查所带条件，缺少共享标签时不再扣血；Demo 在进入播放模式后创建日志闭包，等待场景加载完成并断言已加载。原有业务断言保留。
- `ConfigLoaderTests` 9/9（含 runtimeCue、runtimeMmc 同一例及 JsonReload 两例）、`ConfigWorkflowTests` 4/4、`GasChoiceTests` 6/6；`ProductionGASRegressionTests` 53/53 已含附加条件 6（标签 3、空条件 2、共享冷却 1）；Demo 7/7。
- `ExternalEcsHostTests` 3/3，旧宿主 `LegacyOverrideStillReceivesAcceptedFrameEvents` 通过；ContentPacks 14/14，PersistentAllocation 16/16（ECS 6、GAS 10）；LocalizationCatalog 6/6，十万行八语言构建 119.64 ms、替换 119.73 ms、托管增量 10,129,408 B、百万次命中 77.13 ns/op。上述均为总数子集。
- 证据前缀 `Logs/T025-1213-`：`list.log`、`recompile.log`、`all.json`、`final.xml`、`explicit.xml`、`workflow.xml`、`verified.log`（发现与结果无缺失或多余名称）、`after.log`。未验独立 UPM、Player、独立 Inventory 树或批处理退出。

## 2026-12-13 六包收拢后主树专项

Unity 2022.3.62f2c1 在线刷新并复编通过。Assets 源码模式下，`CompilationPipeline` 的 `Assembly.defines` 未列出 `NF_CONFIG_AVAILABLE`，但两个适配程序集的 Bee `.rsp` 均实含 `-define:NF_CONFIG_AVAILABLE` 及迁移后的 `Integrations` 源文件；编辑器各加载一份 `NexusFramework.GAS.Config`、`NexusFramework.LocalizationForConfig`。扫描 `Assets` 与 `Packages` 下 1133 个 GUID、32 个 asmdef 名称均无重复。

EditMode 发现 769 个不同完整名，前轮 766 项无缺失，仅新增 `CopyTo` 的缓冲复用、空组清空、空引用拒绝三例。串行六轮 XML 与所选清单逐名一致，**346/346 通过**，非全量重跑：CarrierGroupIndexTests 11、ContentPacks 14、Localization 6、LocalizationForConfig 4、ConfigDataPacks 48、GAS 名称筛选 262 加单跑 Explicit 1。后两轮含 GasConfigOfficialTests 10、ProductionGASRegressionTests 53、ConfigLoaderTests 9；磁盘原有 runtimeCue、runtimeMmc 及 JsonReload 两例均保留并通过。

证据：`Logs/T025-six-*.xml` 及同前缀的 `compile.log`、`duplicates.log`、`audit.log`、`defines.log`、`loaded.log`、`list.log`、`verified.log`。不代表独立 UPM 或 Player 验收。

## 原工作区联验

Unity 全量 EditMode 发现 682 项，681 通过、0 失败、0 不确定、1 跳过。核对 `p004-binding-cue-bridge-all.xml` 与 `p004-binding-cue-bridge-generate.xml`：唯一跳过项 `NexusFramework.GasConfigOfficial.Tests.GasConfigOfficialTests.EditorToolsValidateAndGenerateEmptyProject` 单独执行 1/1 通过。全量包含上述四项新增回归。未验证独立 UPM 或 Player，未覆盖所有旧表类型及所有自定义宿主。
