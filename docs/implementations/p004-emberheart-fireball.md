# P004 EmberheartDemo 技能配置实现

基线：`a2cbd4e8462eeab07a9e2f0b5565dd8f1774b010`。

本切片共 6 个文件：修改 2 个 Demo 源文件，新增 1 个测试及其 `.meta`、1 份实现记录和 1 份验收记录，不删除文件。

## 技能逻辑注册、参数与费用

`DemoConfigLoader.RegisterAbilities` 在安装四个纯 C# 配置前，显式向现有 `AbilityLogicFactory` 注册火球、治疗、毒击、力量增益的逻辑类型。`DemoAbilityConfigs` 使用相同的类型全名作为工厂键。四个工厂都显式传入其无业务参数类型 `XParamNone`。注册和配置仍在 Demo，不依赖旧测试宿主扫描，也不修改全局工厂或表格桥接。

`DemoFireballLogic.ActivateAbility` 先运行现有 `TaskDoCost`，由原费用原型直接扣除 30 MP，再沿用 `ApplyEffectToOwner` 对自身施加 50 点火焰伤害。费用预检、属性事件和发布时序仍由生产框架负责；未改冷却或其他技能的行为。

`EmberheartDemoRegressionTests` 通过 Unity 编辑器测试进入 Play Mode，打开真实场景，使用场景的现有入口及发布日志观察施法。另以真实 Demo 宿主验证法力不足时，即使请求受理，也不激活、不耗费、不自伤。对应 [T027 独立验收记录](../tests/T027-emberheart-fireball.md)。
