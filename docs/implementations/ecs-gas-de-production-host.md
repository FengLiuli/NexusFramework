# R013 D/E：生产 GAS 宿主回归实现记录

基线：`a2cbd4e8462eeab07a9e2f0b5565dd8f1774b010`。交付共 3 个文件：修改 1 个现有夹具，新增本实现记录及独立验收记录各 1 个，无删除。仅扩充生产宿主回归，不改共享运行时、IS004、Config、GAS 表格或 Inventory。

## 生产宿主夹具

[ProductionGASRegressionTests.cs](../../Assets/Tests/Runtime/ProductionGASRegressionTests.cs) 继续使用继承生产 `GASArchitecture` 的 `Host`。`Host` 支持显式传入架构实例编号，让第二个宿主走自身的 World、配置、发布事件和计时器。`ImmediateCostLogic` 依次调用现有 `TaskDoCost` 和 `TaskDoCooldown`，后者对未配置冷却的技能无操作；延后路径仍用生产 `ALTimeline`，配置两条路径共享同一个冷却标签。

- **D 根与级联**：`ICarrierService.Submit(CreateCarrier)` → `RequestEnableGASCarrier` 绑定已存在根 → 生产技能与效果入口挂载战斗状态 → `RequestDestroyGASCarrier` 走通用根销毁。普通 Carrier 通过 `ECSCarrierService.TryGetStoredEntity` 读取真实根；启用后检查同一映射、唯一 ASC 根、两种属性查询和双向表现绑定。持续效果以旧根为来源、存活根为目标，使得源销毁后仍能观察目标效果缓冲、属性、标签反查是否清除；同目标的无关 Buff 留作隔离对照。销毁时同时核对技能实体及费用效果原型。零步长帧保留尚未消费的效果实体，另排入与销毁冲突的旧根技能请求。第二架构持有同号 Carrier，事件和属性分别归各自宿主。
- **E 同步判定**：两个独立技能在同个执行帧进入 `RequestActivateAbility`，以 `GlobalTimer` 约束只推进一次逻辑步。批次回执只表示申请已投递；激活事件和运行时活跃实体表示实际通过。两次扣费都有足够法力，唯一的阻挡变量是共享冷却是否在第一次激活原定时点触发。立即路径调用真实冷却任务，不直接写标签、不手动驱动效果子系统；时间轴路径保持原来的任务帧。公开查询仍遵守发布边界。
