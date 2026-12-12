# T025 P004 属性绑定、持续 Cue 与技能参数桥接

受测范围：Windows Unity `2022.3.62f2c1`，协调工作树 `f70b89b` 加 T024 的重复施法补丁及本轮改动。实现分别见[绑定与桥接](../implementations/p004-binding-and-ability-param.md)、[持续 Cue](../implementations/p004-duration-cue.md)。下列文件名均相对本地 `Logs/`，不是版本控制内资产。

| 场景 | 修复前 | 修复后 |
|---|---|---|
| 绑定初值与跨宿主重绑 | 已发布 30，初值仍为 -1 | 初次读到 30；换到同号角色的新宿主后读到 50，旧宿主扣费不串入，新宿主在发布后更新到 43。 |
| 重复绑定与解绑 | 解绑后竟收到 23 | 重复绑定、重复解绑后不再响应属性变化。 |
| Luban 技能映射 | `cfg.ALApplyEffect.Param.IDs` 中的 17、23 均丢失 | 执行正式生成器后，实际生成的映射方法保留两个 ID。此次不等同于旧示例表全部具备运行时逻辑。 |
| 持续 Cue | 生产 World 内 `GameplayCueBase.Play` 使用未绑定的 EntityManager，抛 `NullReferenceException` | 真实效果从另一角色施加到有表现对象的目标；启动、结束各一次，目标对象均正确，持续中不提前结束。未覆盖销毁途中强制终止或对象池复用。 |

修复前 `p004-bind-bridge-red.xml` 三项失败，修复后 `p004-bind-bridge-green.xml` 3/3；持续 Cue 修复前 `p004-duration-cue-red.xml` 失败，日志已记录测试结束，退出滞留的自有进程已停止。修复后包含旧宿主和生成器在内的 `p004-duration-cue-green.xml` 14/14。各轮不累加。

## 最终工作区联验

Unity 全量 EditMode 发现 682 项，681 通过、0 失败、0 不确定、1 跳过。核对 `p004-binding-cue-bridge-all.xml` 与 `p004-binding-cue-bridge-generate.xml`：唯一跳过项 `NexusFramework.GasConfigOfficial.Tests.GasConfigOfficialTests.EditorToolsValidateAndGenerateEmptyProject` 单独执行 1/1 通过。全量包含上述四项新增回归。未验证独立 UPM 或 Player，未覆盖所有旧表类型及所有自定义宿主。
