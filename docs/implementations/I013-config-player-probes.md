# I013 Config Player 与键成本探针

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| 同一场景的 Player 正确性探针 | 已完成 | 未发布工作区：独立 Config Demo 响应 `-nf-config-verify`，用退出码和结构化日志给出判断。 |
| 十万行成本探针 | 已完成 | 未发布工作区：按显式参数启用键基线及完整 Config 的分阶段采样。 |

## 范围与实际改动

- `NexusFramework.Config` → 配置与数据包 → Player 验收场景与键成本探针。

沿用 [I011 的场景和真实生成入口](I011-config-production-onboarding.md)，新增一个演示侧分部文件，不修改表合并或外部字符串键。场景探针验证正常注册、本体与覆盖、类型不符、重复来源不改变读表结果；只有显式传入 `-nf-config-verify` 才需要 Player 自动退出。`-nf-config-bench` 增加 100,000 行合规输入的比较：相同值域和命中/缺失顺序，分开测纯字典字符串/整数 hash、装载、查找和保留字节，另外测 JSON 解析、真实强类型 Config 行注册及查询。用统一的查找校验值排除操作数量或结果不一致；使用 `GC.GetTotalMemory` 的保留内存估算，不把它当作进程峰值。字典阶段先独立测量并保留已采样字典，避免先前配置树或字典在测量窗口被回收；随后再测完整 Config。热身仅用于预热，不计入三次结果。

## NF 组件代码索引

- [ConfigDemoRunner.cs](../../Assets/ConfigDemo/ConfigDemoRunner.cs) · `Verify`：两种后端共享的真实生成行功能探针。
- [ConfigDemoRunner.Benchmark.cs](../../Assets/ConfigDemo/ConfigDemoRunner.Benchmark.cs) · `RunBenchmarkIfRequested`、`MeasureDictionary`、`MeasureConfig`：输入、校验与各阶段采样。
