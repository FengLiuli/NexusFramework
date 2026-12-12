# Config 外部宿主兼容性探针验收

最后编辑版本：未发布。实现见[外部宿主探针](../implementations/config-external-host-probe.md)。

2026-12-11，Windows，Unity `2022.3.62f2c1`。受测树为 `bffd2b91df0aa3e2b8003d8343d39d86bcbc23ec` 加未提交的独立测试；与集成提交 `a2cbd4e8462eeab07a9e2f0b5565dd8f1774b010` 比对时，Core、Config 和原有 Config 测试目录无差异。以 Unity batchmode 的 `-runTests -testPlatform EditMode -assemblyNames NexusFramework.Config.Tests` 执行，退出码 0；NUnit XML 为 **48 通过、0 失败、0 跳过**（含两项新增用例）。原始 XML 与日志在忽略的 `Logs/config-external-host.*`。

| 场景 | 实测 |
|---|---|
| 不继承 `Architecture`，不提供协调器 | 可注册并读取行；宿主显式关闭后，借出的表视图清空，再次登记得到 `NotInitialized`，不再调用数据源。不据此承诺回调内关闭保护。 |
| 不继承 `Architecture`，提供旧协调器 | 首表加载回调请求关闭，得到未完成的 `Queued` 回执，回调内重入得到 `RegistrationInProgress`；次表加载仍能读到首表已提交数据。关闭准备回调可读到末表已提交数据，此时重入标记已复位，关闭意图使新登记得到 `NotInitialized`；完成回调看到视图清空，随后原调用返回两张表的成功结果，模型已解绑，关闭后登记不再读源。 |

此结果验证 Config 对外部宿主两条既有路径的兼容性，不验证夹具之外的宿主实现、工厂、ECS、PlayMode 或独立 UPM，也不构成旧接口退役证据。纳入集成线后需在其实际合入树上重跑 Config 测试；本次数字不计入既有 648 项联验。
